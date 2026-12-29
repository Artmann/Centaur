using System.Text;
using Avalonia.Input;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;

namespace Centaur.App;

/// <summary>
/// What the user sends to the shell: a key turned into the bytes the pty expects, and the
/// bookkeeping that hangs off it - dismissing a stale suggestion, and recording the command
/// on Enter.
///
/// Split out of <see cref="TerminalControl"/> because none of it is Avalonia's business
/// beyond the key itself; the control keeps the routing and marks the key handled.
/// </summary>
public sealed class TerminalInput
{
    readonly ShellChannel shell;
    readonly InlineSuggestions suggestions;
    readonly ITerminalEvents events;

    // Only for the modes: DECCKM decides which form the cursor keys take, and it flips
    // whenever a full-screen program starts or exits, so it is read per keystroke.
    readonly VtParser parser;

    readonly ShellPromptState prompt;

    public TerminalInput(
        ShellChannel shell,
        InlineSuggestions suggestions,
        ITerminalEvents events,
        VtParser parser
    )
    {
        this.shell = shell;
        this.suggestions = suggestions;
        this.events = events;
        this.parser = parser;
        prompt = new ShellPromptState(parser);
    }

    /// <summary>Whether the shell is at its own prompt, which decides who gets Ctrl+R and
    /// whether a paste is typed or left to the shell's line editor.</summary>
    public ShellPromptState Prompt => prompt;

    /// <summary>Where the bytes go. The pane's shell; tests swap in a recorder, since a shell
    /// that was never started has nowhere to write.</summary>
    public Action<byte[]> Send
    {
        get => send ?? shell.Send;
        init => send = value;
    }

    Action<byte[]>? send;

    /// <summary>
    /// Registers the picker list's keys. Each declines when the list has no use for it - Down
    /// with no ghost showing, Enter or Esc with the list closed - so the key reaches the shell
    /// exactly as before.
    /// </summary>
    public KeyShortcutTable AddSuggestionKeys(KeyShortcutTable table) =>
        table
            .Add(Key.Down, KeyModifiers.None, OpenOrMoveDown)
            .Add(Key.Up, KeyModifiers.None, () => suggestions.MoveSelection(-1))
            .Add(Key.Enter, KeyModifiers.None, AcceptListSelection)
            .Add(Key.Tab, KeyModifiers.None, AcceptSuggestion)
            .Add(Key.Escape, KeyModifiers.None, suggestions.CloseList);

    /// <summary>
    /// Registers the history search keys. Ctrl+R opens it only while the integrated shell sits
    /// at its prompt; anywhere else - a command running, a full-screen program, a shell with no
    /// integration - it declines, and the program gets the 0x12 its own reverse search wants.
    /// Ctrl+Shift+R opens the search whatever is running, so it is always within reach.
    /// </summary>
    public KeyShortcutTable AddHistorySearchKeys(KeyShortcutTable table, Action openSearch) =>
        // Ctrl+Shift+R first: the Ctrl+R entry would match it too, and decline it mid-command.
        table
            .Add(Key.R, KeyModifiers.Control | KeyModifiers.Shift, openSearch)
            .Add(
                Key.R,
                KeyModifiers.Control,
                () =>
                {
                    if (!prompt.AtPrompt)
                    {
                        return false;
                    }

                    openSearch();
                    return true;
                }
            );

    /// <summary>
    /// A key the shortcut table does not route still has to close the list when it edits the
    /// line behind its back: a Ctrl or Alt combination - a paste, a copy, a shell binding - or
    /// Shift+Insert. A bare modifier is only the start of a chord, so it leaves the list alone.
    /// </summary>
    public void NoteKeyDown(Key key, KeyModifiers modifiers)
    {
        var chord =
            (modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0
            || (key == Key.Insert && modifiers == KeyModifiers.Shift);
        if (chord && !IsModifierKey(key) && suggestions.List.IsOpen)
        {
            suggestions.Clear();
        }
    }

    /// <summary>The kind of key a latency sample is filed under: the keys whose answer comes
    /// from somewhere other than the line editor's echo - history, completion, a new prompt -
    /// get their own, so a slow one cannot hide among the letters.</summary>
    public static string KindOf(Key key, KeyModifiers modifiers) =>
        (key, modifiers.HasFlag(KeyModifiers.Control)) switch
        {
            (Key.Up, false) => "up",
            (Key.Down, false) => "down",
            (Key.Enter, false) => "enter",
            (Key.Tab, false) => "tab",
            (Key.Back, false) => "backspace",
            (Key.Left or Key.Right or Key.Home or Key.End, false) => "cursor",
            (_, true) => "ctrl",
            _ => "other",
        };

    /// <summary>The bytes a key press sends, or null when the key has nothing to send.</summary>
    public byte[]? Encode(Key key, KeyModifiers modifiers) =>
        modifiers.HasFlag(KeyModifiers.Control)
            ? ControlByteFor(key)
            : EncodeTypedKey(key, modifiers);

    /// <summary>Tab accepts the inline suggestion, or declines so it reaches the shell as a
    /// tab - which is what the user wanted when there is nothing to accept.</summary>
    public bool AcceptSuggestion()
    {
        if (AcceptListSelection())
        {
            return true;
        }

        var ghost = suggestions.TakeGhost();
        if (ghost == null)
        {
            return false;
        }

        Send(Encoding.UTF8.GetBytes(ghost));
        return true;
    }

    // Enter or Tab in the list: the highlighted command goes on the line without its Enter,
    // so the user can still edit it before running it.
    bool AcceptListSelection()
    {
        var remainder = suggestions.TakeSelection();
        if (remainder == null)
        {
            return false;
        }

        if (remainder.Length > 0)
        {
            Send(Encoding.UTF8.GetBytes(remainder));
        }

        return true;
    }

    // A read-only pane would drop whatever the list accepted, so it does not open one.
    bool OpenOrMoveDown() =>
        suggestions.List.IsOpen
            ? suggestions.MoveSelection(1)
            : !shell.IsReadOnly && suggestions.OpenList();

    static bool IsModifierKey(Key key) =>
        key
            is Key.LeftCtrl
                or Key.RightCtrl
                or Key.LeftAlt
                or Key.RightAlt
                or Key.LeftShift
                or Key.RightShift
                or Key.LWin
                or Key.RWin;

    /// <summary>A command picked out of reverse search is treated exactly like one the user
    /// typed: it is submitted the way Enter submits one, and sent with its Enter already
    /// attached.</summary>
    public void RunCommand(string command)
    {
        NoteSubmitted(command);
        Send(Encoding.UTF8.GetBytes(command + "\r"));
    }

    // Ctrl+A is 0x01, Ctrl+C (with nothing selected) 0x03, and so on through Ctrl+Z. Any
    // other Ctrl combination has no byte of its own and is left unsent.
    byte[]? ControlByteFor(Key key)
    {
        if (key is < Key.A or > Key.Z)
        {
            return null;
        }

        suggestions.Clear();
        prompt.NoteChordSent();
        return [(byte)(key - Key.A + 1)];
    }

    // The unmodified path. Suggestion bookkeeping happens here rather than in the encoder
    // because it depends on what the pane knows - the typed line, and whether it is read-only.
    byte[]? EncodeTypedKey(Key key, KeyModifiers modifiers)
    {
        if (key == Key.Enter && !shell.IsReadOnly)
        {
            CaptureSubmittedCommand();
        }

        if (
            key
            is Key.Up
                or Key.Down
                or Key.Escape
                or Key.Back
                or Key.Delete
                or Key.Left
                or Key.Home
                or Key.End
        )
        {
            suggestions.Clear();
        }

        return TerminalKeyEncoder.Encode(key, modifiers, parser.Modes.ApplicationCursorKeys);
    }

    // Without integration, Enter is the only moment the typed line is still on screen and
    // known to be complete, so history and directory tracking both hang off it.
    void CaptureSubmittedCommand() => NoteSubmitted(suggestions.ReadTypedInput());

    // Everything that hangs off a command being submitted, by Enter or by reverse search:
    // history, directory tracking, and the suggestions waiting for the next prompt.
    void NoteSubmitted(string? command)
    {
        if (!string.IsNullOrWhiteSpace(command))
        {
            PublishUnlessIntegrated(command.Trim());
            shell.NoteCommandSubmitted(command.Trim());
        }

        suggestions.NoteCommandSubmitted();
        prompt.NoteCommandSubmitted();
    }

    // An integrated shell reports the command it actually runs (OSC 633;E), and the pane
    // records that instead - see ShellReports. Recording here too would count it twice.
    void PublishUnlessIntegrated(string command)
    {
        if (!shell.IsIntegrated)
        {
            events.Publish(new CommandSubmittedEvent(command, shell.WorkingDirectory));
        }
    }
}

using System.Text;
using Avalonia.Threading;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Centaur.Rendering;

namespace Centaur.App;

/// <summary>
/// The greyed-out completion shown ahead of the cursor, and the bookkeeping that decides when
/// it is allowed to appear.
///
/// A shell without integration never tells us where its prompt ends, so we record the cursor
/// column at the moment output stops arriving and treat everything typed after it as the
/// user's input. That is also why suggestions stay off between pressing Enter and the next
/// prompt landing: until then the cursor is somewhere in the command's own output.
///
/// An integrated shell marks the end of its prompt with OSC 133;B, and that is when the empty
/// prompt gets a ghost of its own: the command most used in this pane's folder.
///
/// Each pane owns one of these and its own <see cref="SuggestionState"/>, so typing in one
/// pane never moves the ghost drawn in another.
///
/// It also owns the pane's picker list, opened with Down while a ghost is showing. While the
/// list is open the ghost shows the highlighted command, so the two never disagree.
///
/// Shares the pane's buffer lock, because reading the typed line means reading the live grid.
/// </summary>
public sealed class InlineSuggestions
{
    readonly SuggestionState state;
    readonly VtParser parser;
    readonly object bufferLock;
    readonly Action markDirty;
    readonly Func<string?> directory;

    ISuggestionProvider? provider;
    int promptEndColumn;

    // What the user has typed at this prompt as of the last refresh, keystrokes the shell has
    // not echoed yet included - the text the ghost and the list complete. UI thread only.
    string typed = string.Empty;

    // True from Enter until the next prompt has finished being drawn.
    bool awaitingPrompt = true;

    // Bumped on the UI thread by every keystroke and submit. The prompt-end refresh is posted
    // from the PTY thread and drops itself if the user acted since, because it reads input
    // from the grid alone and would overwrite a ghost computed for what was just typed.
    int inputGeneration;

    // 1 once the user has typed since the last prompt end or submit. Set before a prompt ends,
    // it is type-ahead the shell will echo after the prompt, so no empty-prompt ghost.
    int typedSinceSubmit;

    /// <param name="directory">The pane's folder, read on the UI thread.</param>
    public InlineSuggestions(
        SuggestionState state,
        VtParser parser,
        object bufferLock,
        Action markDirty,
        Func<string?> directory
    )
    {
        this.state = state;
        this.parser = parser;
        this.bufferLock = bufferLock;
        this.markDirty = markDirty;
        this.directory = directory;
        Overlay = new SuggestionOverlay(state);
        ListOverlay = new SuggestionListOverlay(
            List,
            () => parser.ActiveBuffer.rows,
            OverlayTheme.DimColor
        );
    }

    /// <summary>Draws this pane's ghost, and only this pane's.</summary>
    public SuggestionOverlay Overlay { get; }

    /// <summary>The picker list of alternatives to the ghost.</summary>
    public SuggestionListState List { get; } = new();

    /// <summary>Draws this pane's picker list.</summary>
    public SuggestionListOverlay ListOverlay { get; }

    /// <summary>
    /// Runs an action on the UI thread, in posting order. It must be the same queue the
    /// pane's folder reports go through - <c>Dispatcher.UIThread.Post</c>, as
    /// <see cref="ShellReports"/> uses in the app - so a prompt's suggestion is computed after
    /// that prompt's folder has been applied. Tests swap in a queue they drain themselves.
    /// </summary>
    public Action<Action> Post { get; init; } = action => Dispatcher.UIThread.Post(action);

    /// <summary>Where completions come from. Null disables suggestions entirely.</summary>
    public ISuggestionProvider? Provider
    {
        get => provider;
        set => provider = value;
    }

    /// <summary>
    /// Records where the prompt ends. Call from the PTY read loop with the buffer lock held:
    /// while output is still arriving, wherever the cursor stopped is the end of the prompt.
    /// </summary>
    public void NoteParsedOutput()
    {
        if (awaitingPrompt)
        {
            promptEndColumn = parser.ActiveBuffer.cursorX;
        }

        // A full-screen program took over the display: nothing on it is a prompt to complete.
        if (parser.IsAlternateScreen && List.IsOpen)
        {
            List.Close();
            state.Clear();
        }
    }

    /// <summary>
    /// OSC 133;B: an integrated shell has finished drawing its prompt. Raised on the PTY read
    /// thread with the buffer lock held, so the cursor sits exactly where the prompt ends.
    ///
    /// The suggestion itself is computed on the UI thread. The OSC 7 for this same prompt came
    /// earlier in the stream and was posted there already, but may not have run yet; reading
    /// the folder here could rank against the folder the pane just left.
    /// </summary>
    public void NotePromptEnded()
    {
        promptEndColumn = parser.ActiveBuffer.cursorX;
        awaitingPrompt = false;

        // A list opened at the previous prompt must not accept into this one.
        List.Close();

        // Generation first: a keystroke landing after this read bumps it, and one landing
        // before it has already set the flag the exchange reads.
        var generation = Volatile.Read(ref inputGeneration);
        if (Interlocked.Exchange(ref typedSinceSubmit, 0) == 1)
        {
            return;
        }

        Post(() =>
        {
            if (Volatile.Read(ref inputGeneration) == generation)
            {
                Refresh(null, allowEmptyInput: true);
            }
        });
    }

    /// <summary>The user has typed; the prompt is behind us and the suggestion can update.</summary>
    public void NoteTypedText(string text)
    {
        Interlocked.Exchange(ref typedSinceSubmit, 1);
        Interlocked.Increment(ref inputGeneration);
        awaitingPrompt = false;
        Refresh(text, allowEmptyInput: false);
        RefillList();
    }

    /// <summary>Up to <paramref name="limit"/> past commands that complete what is typed,
    /// best first, ranked for this pane's folder.</summary>
    public IReadOnlyList<string> Candidates(int limit)
    {
        if (provider == null)
        {
            return [];
        }

        return provider.GetSuggestions(typed, directory(), limit);
    }

    /// <summary>Down at a ghost: lists the alternatives with the ghost's command highlighted.
    /// Declines when no ghost is showing, so Down reaches the shell.</summary>
    public bool OpenList()
    {
        var (ghost, column, row) = state.Read();
        if (string.IsNullOrEmpty(ghost) || parser.IsAlternateScreen)
        {
            return false;
        }

        var items = Candidates(SuggestionListOverlay.MaxRows);
        if (items.Count == 0 || !HasRoomForList(row, items.Count))
        {
            return false;
        }

        List.Open(items, Math.Max(0, column - typed.Length), row);
        ShowSelected();
        return true;
    }

    // A pane one row tall has nowhere to put the list but over the prompt, so Down goes to
    // the shell there instead.
    bool HasRoomForList(int row, int itemCount)
    {
        int rows;
        lock (bufferLock)
        {
            rows = parser.ActiveBuffer.rows;
        }

        return SuggestionListOverlay.PlaceRows(row, rows, itemCount, 0, 0) != null;
    }

    /// <summary>Moves the highlight and the ghost with it. Declines when the list is closed.</summary>
    public bool MoveSelection(int delta)
    {
        if (!List.IsOpen)
        {
            return false;
        }

        List.Move(delta);
        ShowSelected();
        return true;
    }

    /// <summary>
    /// Closes the list and returns what must be typed to turn the line into the highlighted
    /// command: empty when that is no longer safe, null when the list was not open.
    ///
    /// Safe means the line is still what the list was built for. The shell may since have
    /// echoed text the pane was never told about, a paste say, and a remainder computed for
    /// the old line would land on the new one mangled.
    /// </summary>
    public string? TakeSelection()
    {
        var selected = List.Take().SelectedItem;
        if (selected == null)
        {
            return null;
        }

        state.Clear();
        markDirty();

        var onScreen = ReadTypedLine();
        var lineUnchanged = typed.StartsWith(onScreen, StringComparison.Ordinal);

        return lineUnchanged && Extends(selected, typed) ? selected[typed.Length..] : string.Empty;
    }

    /// <summary>Closes the list and puts the ghost back on the best match. Declines when the
    /// list was not open, so Esc reaches the shell.</summary>
    public bool CloseList()
    {
        var taken = List.Take();
        if (!taken.IsOpen)
        {
            return false;
        }

        ShowGhost(taken.Items[0]);
        markDirty();
        return true;
    }

    /// <summary>A command was submitted, so wait for the next prompt before suggesting again.</summary>
    public void NoteCommandSubmitted()
    {
        Interlocked.Exchange(ref typedSinceSubmit, 0);
        Interlocked.Increment(ref inputGeneration);
        List.Close();
        state.Clear();
        typed = string.Empty;
        awaitingPrompt = true;
    }

    /// <summary>The current suggestion, consumed - null when there is nothing to accept.</summary>
    public string? TakeGhost()
    {
        var (ghost, _, _) = state.Read();
        if (string.IsNullOrEmpty(ghost))
        {
            return null;
        }

        state.Clear();
        return ghost;
    }

    /// <summary>Drops the ghost and closes the list: the key that called this edits or
    /// leaves the line in a way neither can follow.</summary>
    public void Clear()
    {
        List.Close();
        state.Clear();
        markDirty();
    }

    /// <summary>Everything typed since the prompt ended, trailing spaces trimmed.</summary>
    public string ReadTypedInput() => ReadTypedLine().TrimEnd();

    // Everything typed since the prompt ended, as it stands - a trailing space is part of what
    // the next keystroke extends, so suggestions must not trim it.
    string ReadTypedLine()
    {
        lock (bufferLock)
        {
            var buffer = parser.ActiveBuffer;
            var length = buffer.cursorX - promptEndColumn;
            if (length <= 0)
            {
                return string.Empty;
            }

            var row = buffer.GetRow(buffer.cursorY);
            var typed = new StringBuilder(length);
            for (var i = 0; i < length; i++)
            {
                var codepoint = row[promptEndColumn + i].codepoint;
                if (codepoint != Cell.WideSpacer)
                {
                    typed.Append(char.ConvertFromUtf32(codepoint));
                }
            }

            return typed.ToString();
        }
    }

    /// <param name="appendedText">
    /// Text the user just typed that the shell has not echoed back yet, so it is not in the
    /// grid. It counts as input and shifts the ghost's column.
    /// </param>
    /// <param name="allowEmptyInput">
    /// Whether an empty line gets a suggestion. Only at a freshly marked prompt: there the
    /// folder's usual command is offered, while a line emptied by typing stays bare.
    /// </param>
    void Refresh(string? appendedText, bool allowEmptyInput)
    {
        // No provider, or a full-screen program owns the display: nothing to complete.
        if (provider == null || parser.IsAlternateScreen || awaitingPrompt)
        {
            state.Clear();
            markDirty();
            return;
        }

        var input = ReadTypedLine() + appendedText;
        typed = input;
        var match = Suggest(input, allowEmptyInput);

        if (match != null && Extends(match, input))
        {
            var (column, row) = GhostPosition(appendedText);
            state.Update(match[input.Length..], column, row);
        }
        else
        {
            state.Clear();
        }

        markDirty();
    }

    // Typing refilters an open list; the refresh before this already put the best match in
    // the ghost, so the ghost follows the highlight again only once the list knows its items.
    void RefillList()
    {
        if (!List.IsOpen)
        {
            return;
        }

        var (ghost, _, _) = state.Read();
        List.Refill(string.IsNullOrEmpty(ghost) ? [] : Candidates(SuggestionListOverlay.MaxRows));
        ShowSelected();
    }

    // The ghost shows the highlighted command's remainder, at the spot the ghost already
    // occupies - right after what was typed.
    void ShowSelected()
    {
        var selected = List.Read().SelectedItem;
        if (selected != null)
        {
            ShowGhost(selected);
        }

        markDirty();
    }

    void ShowGhost(string command)
    {
        var (_, column, row) = state.Read();
        if (Extends(command, typed))
        {
            state.Update(command[typed.Length..], column, row);
        }
    }

    // Whether the command is the typed text plus more, compared the way HistoryRanking matches
    // prefixes - so a candidate it offered for "GIT" completes it rather than being refused for
    // its case. Anything else would leave a mangled remainder on the line.
    static bool Extends(string command, string typed) =>
        command.Length > typed.Length
        && command.StartsWith(typed, StringComparison.OrdinalIgnoreCase);

    string? Suggest(string input, bool allowEmptyInput)
    {
        if (provider == null || (string.IsNullOrWhiteSpace(input) && !allowEmptyInput))
        {
            return null;
        }

        var matches = provider.GetSuggestions(input, directory(), 1);
        return matches.Count > 0 ? matches[0] : null;
    }

    // Where the ghost text starts. The shell has not echoed appendedText yet, so the cursor
    // is still sitting behind it.
    (int column, int row) GhostPosition(string? appendedText)
    {
        lock (bufferLock)
        {
            var buffer = parser.ActiveBuffer;
            return (buffer.cursorX + (appendedText?.Length ?? 0), buffer.cursorY);
        }
    }
}

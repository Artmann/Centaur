namespace Centaur.Core.Terminal;

/// <summary>
/// Whether the pane's own shell is waiting at its prompt, as opposed to something it launched
/// owning the keyboard. Keys Centaur borrows from the shell - Ctrl+R for history search - are
/// only taken while this holds, so a program that wants them (bash's reverse search inside
/// wsl or ssh, fzf, a REPL, vim) gets them everywhere else.
///
/// Only an integrated shell can prove it is at its prompt, by ending each one with OSC 133;B.
/// From a submitted command until the next such mark, whatever that command started owns the
/// terminal. The pane sees most submissions itself, and the shell's OSC 133;C covers the ones it
/// cannot: a line typed ahead of the prompt, or the later lines of a paste. A full-screen program on the alternate screen owns it regardless. A shell without
/// integration never sends the mark, so it is never considered at its prompt.
/// </summary>
public sealed class ShellPromptState
{
    readonly VtParser parser;

    // Set on the PTY read thread, read on the UI thread.
    volatile bool promptShown;

    // Set on the PTY read thread, cleared from the UI thread.
    volatile bool pasteOffered;

    public ShellPromptState(VtParser parser)
    {
        this.parser = parser;
        parser.Osc.PromptEnded += () =>
        {
            pasteOffered = parser.Osc.PromptOffersPaste;
            promptShown = true;
        };
        parser.Osc.CommandStarted += () => promptShown = false;
    }

    /// <summary>True while the integrated shell's prompt is the thing taking keys.</summary>
    public bool AtPrompt => promptShown && !parser.IsAlternateScreen;

    /// <summary>A command was submitted: until the next prompt, it owns the keyboard.</summary>
    public void NoteCommandSubmitted() => promptShown = false;

    /// <summary>
    /// True when the shell's line editor is sure to insert this clipboard text itself on
    /// Ctrl+V. Anything else reading the keyboard would swallow the key and lose the paste, so
    /// any doubt means no. A line break is typed too: pasting one runs the line, and the
    /// editor's own paste would only add a line to it.
    /// </summary>
    public bool CanPasteLine(string text) =>
        AtPrompt && pasteOffered && text.AsSpan().IndexOfAny('\r', '\n') < 0;

    /// <summary>A Ctrl chord went to the shell. Its key handler may hand the keyboard to a
    /// program without the line ending, as fzf's do, so the offer lapses until the next prompt.</summary>
    public void NoteChordSent() => pasteOffered = false;
}

namespace Centaur.Core.Terminal;

/// <summary>
/// Whether the pane's own shell is waiting at its prompt, as opposed to something it launched
/// owning the keyboard. Keys Centaur borrows from the shell - Ctrl+R for history search - are
/// only taken while this holds, so a program that wants them (bash's reverse search inside
/// wsl or ssh, fzf, a REPL, vim) gets them everywhere else.
///
/// Only an integrated shell can prove it is at its prompt, by ending each one with OSC 133;B.
/// From a submitted command until the next such mark, whatever that command started owns the
/// terminal; a full-screen program on the alternate screen owns it regardless. A shell without
/// integration never sends the mark, so it is never considered at its prompt.
/// </summary>
public sealed class ShellPromptState
{
    readonly VtParser parser;

    // Set on the PTY read thread, read on the UI thread.
    volatile bool promptShown;

    public ShellPromptState(VtParser parser)
    {
        this.parser = parser;
        parser.Osc.PromptEnded += () => promptShown = true;
    }

    /// <summary>True while the integrated shell's prompt is the thing taking keys.</summary>
    public bool AtPrompt => promptShown && !parser.IsAlternateScreen;

    /// <summary>A command was submitted: until the next prompt, it owns the keyboard.</summary>
    public void NoteCommandSubmitted() => promptShown = false;
}

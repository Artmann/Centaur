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
    }

    /// <summary>Draws this pane's ghost, and only this pane's.</summary>
    public SuggestionOverlay Overlay { get; }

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
    }

    /// <summary>Up to <paramref name="limit"/> past commands that complete what is typed,
    /// best first, ranked for this pane's folder.</summary>
    public IReadOnlyList<string> Candidates(int limit)
    {
        if (provider == null)
        {
            return [];
        }

        return provider.GetSuggestions(ReadTypedInput(), directory(), limit);
    }

    /// <summary>A command was submitted, so wait for the next prompt before suggesting again.</summary>
    public void NoteCommandSubmitted()
    {
        Interlocked.Exchange(ref typedSinceSubmit, 0);
        Interlocked.Increment(ref inputGeneration);
        state.Clear();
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

    public void Clear()
    {
        state.Clear();
    }

    /// <summary>Everything typed since the prompt ended, trailing spaces trimmed.</summary>
    public string ReadTypedInput()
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
            var chars = new char[length];
            for (var i = 0; i < length; i++)
            {
                chars[i] = row[promptEndColumn + i].character;
            }

            return new string(chars).TrimEnd();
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

        var input = ReadTypedInput() + appendedText;
        var match = Suggest(input, allowEmptyInput);

        if (match != null && match.Length > input.Length)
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

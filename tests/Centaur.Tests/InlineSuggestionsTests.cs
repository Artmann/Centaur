using System.Text;
using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The ghost each pane draws: what it suggests at an empty prompt once an integrated shell has
/// marked where the prompt ends (OSC 133;B), and how typing narrows it.
/// </summary>
public class InlineSuggestionsTests : TempDirectory
{
    const string promptEnd = "\x1b]133;B\a";

    readonly CommandHistory history = new();
    readonly RecordingNotifications notifications = new();
    readonly SuggestionExtension provider;

    public InlineSuggestionsTests()
    {
        provider = new SuggestionExtension(history, notifications, TempFile("psreadline.txt"));
    }

    // One pane's worth of suggestion plumbing, wired the way TerminalControl wires it. The UI
    // dispatcher is a queue the test drains, so it can see what ran on which side.
    sealed class Pane
    {
        public required VtParser Parser { get; init; }
        public required SuggestionState State { get; init; }
        public required InlineSuggestions Suggestions { get; init; }
        public required Queue<Action> Posted { get; init; }
        public required object BufferLock { get; init; }

        // What the PTY read loop does with a chunk: parse it and note where the cursor
        // stopped, under the pane's buffer lock.
        public void Output(string text)
        {
            lock (BufferLock)
            {
                Parser.Process(Encoding.UTF8.GetBytes(text));
                Suggestions.NoteParsedOutput();
            }
        }

        public void DrainUiThread()
        {
            while (Posted.Count > 0)
            {
                Posted.Dequeue()();
            }
        }
    }

    Pane CreatePane(Func<string?> directory, Queue<Action>? posted = null)
    {
        var theme = CatppuccinThemes.Macchiato;
        var parser = new VtParser(new ScreenBuffer(80, 24, theme), theme);
        var state = new SuggestionState();
        var queue = posted ?? new Queue<Action>();
        var bufferLock = new object();
        var suggestions = new InlineSuggestions(state, parser, bufferLock, () => { }, directory)
        {
            Provider = provider,
            Post = queue.Enqueue,
        };
        parser.Osc.PromptEnded += suggestions.NotePromptEnded;

        return new Pane
        {
            Parser = parser,
            State = state,
            Suggestions = suggestions,
            Posted = queue,
            BufferLock = bufferLock,
        };
    }

    void RecordTimes(string command, string directory, int times)
    {
        for (var i = 0; i < times; i++)
        {
            history.Record(command, directory);
        }
    }

    // A pane in C:\Code whose integrated shell has just marked the end of its prompt, with
    // history in that folder and a busier command elsewhere.
    Pane PaneAtCodePrompt()
    {
        RecordTimes("git status", @"C:\Code", 3);
        RecordTimes("npm test", @"C:\Code", 1);
        RecordTimes("cargo build", @"C:\Other", 5);
        var pane = CreatePane(() => @"C:\Code");

        pane.Output(@"PS C:\Code> " + promptEnd);
        pane.DrainUiThread();
        return pane;
    }

    [Fact]
    public void PromptEnded_ShowsTopCommandForFolder_AtCursor()
    {
        var pane = PaneAtCodePrompt();

        Assert.Equal(("git status", 12, 0), pane.State.Read());
    }

    /// <summary>A prompt that writes a space after its end mark leaves whitespace as the typed
    /// line. The folder's command does not start with it, so slicing it would drop letters.</summary>
    [Fact]
    public void PromptEnded_WhitespaceAfterMark_ShowsNoMangledGhost()
    {
        RecordTimes("git status", @"C:\Code", 3);
        var pane = CreatePane(() => @"C:\Code");

        pane.Output(@"PS C:\Code>" + promptEnd + " ");
        pane.DrainUiThread();

        Assert.Null(pane.State.Read().text);
    }

    [Fact]
    public void PromptEnded_NoFolderHistory_ShowsNothing()
    {
        RecordTimes("cargo build", @"C:\Other", 5);
        var pane = CreatePane(() => @"C:\Code");

        pane.Output(@"PS C:\Code> " + promptEnd);
        pane.DrainUiThread();

        Assert.Null(pane.State.Read().text);
    }

    [Fact]
    public void PromptEnded_OnAlternateScreen_ShowsNothing()
    {
        RecordTimes("git status", @"C:\Code", 3);
        var pane = CreatePane(() => @"C:\Code");

        pane.Output("\x1b[?1049h" + @"PS C:\Code> " + promptEnd);
        pane.DrainUiThread();

        Assert.Null(pane.State.Read().text);
    }

    [Fact]
    public void Typing_NarrowsTheEmptyPromptGhost()
    {
        var pane = PaneAtCodePrompt();

        pane.Suggestions.NoteTypedText("n");

        Assert.Equal(("pm test", 13, 0), pane.State.Read());
    }

    [Fact]
    public void TwoPanes_GhostsAreIndependent()
    {
        RecordTimes("git status", @"C:\Code", 3);
        RecordTimes("npm test", @"C:\Code", 1);
        RecordTimes("cargo build", @"C:\Rust", 2);
        var left = CreatePane(() => @"C:\Code");
        var right = CreatePane(() => @"C:\Rust");

        left.Output(@"PS C:\Code> " + promptEnd);
        right.Output(@"PS C:\Rust> " + promptEnd);
        left.DrainUiThread();
        right.DrainUiThread();

        Assert.Equal(("git status", 12, 0), left.State.Read());
        Assert.Equal(("cargo build", 12, 0), right.State.Read());

        left.Suggestions.NoteTypedText("n");

        Assert.Equal(("pm test", 13, 0), left.State.Read());
        Assert.Equal(("cargo build", 12, 0), right.State.Read());
    }

    /// <summary>
    /// Type-ahead: a key pressed while the command was still running is echoed by the shell
    /// only after the new prompt. The empty-prompt ghost must not be drawn over it, and the
    /// next keystroke must still complete the typed prefix.
    /// </summary>
    [Fact]
    public void TypedAhead_BeforePromptEnded_NoEmptyPromptGhost()
    {
        RecordTimes("git status", @"C:\Code", 3);
        var pane = CreatePane(() => @"C:\Code");
        pane.Suggestions.NoteCommandSubmitted();

        pane.Suggestions.NoteTypedText("g");
        pane.Output(@"PS C:\Code> " + promptEnd);
        pane.DrainUiThread();
        pane.Output("g");

        Assert.NotEqual("git status", pane.State.Read().text);

        pane.Suggestions.NoteTypedText("i");

        Assert.Equal(("t status", 14, 0), pane.State.Read());
    }

    /// <summary>A key typed after 133;B but before the posted refresh ran: the refresh must
    /// not replace the ghost computed for what was typed with the empty-prompt one.</summary>
    [Fact]
    public void TypedBetweenPromptEndAndRefresh_KeepsTypedGhost()
    {
        RecordTimes("git status", @"C:\Code", 3);
        RecordTimes("npm test", @"C:\Code", 1);
        var pane = CreatePane(() => @"C:\Code");

        pane.Output(@"PS C:\Code> " + promptEnd);
        pane.Suggestions.NoteTypedText("n");
        pane.DrainUiThread();

        Assert.Equal(("pm test", 13, 0), pane.State.Read());
    }

    /// <summary>Text typed at one prompt and submitted is not type-ahead for the next.</summary>
    [Fact]
    public void Submitted_ThenPromptEnded_ShowsEmptyPromptGhost()
    {
        RecordTimes("git status", @"C:\Code", 3);
        var pane = CreatePane(() => @"C:\Code");
        pane.Output(@"PS C:\Code> " + promptEnd);
        pane.DrainUiThread();
        pane.Suggestions.NoteTypedText("x");
        pane.Suggestions.NoteCommandSubmitted();

        pane.Output("\r\n" + @"PS C:\Code> " + promptEnd);
        pane.DrainUiThread();

        Assert.Equal(("git status", 12, 1), pane.State.Read());
    }

    [Fact]
    public void NoIntegration_NoGhostUntilTyped()
    {
        RecordTimes("git status", @"C:\Code", 3);
        var pane = CreatePane(() => @"C:\Code");

        pane.Output("PS> ");
        pane.DrainUiThread();

        Assert.Null(pane.State.Read().text);

        pane.Suggestions.NoteTypedText("g");

        Assert.Equal(("it status", 5, 0), pane.State.Read());
    }

    /// <summary>
    /// The script writes OSC 7 before the prompt and 133;B after it. The folder report is
    /// applied on the UI thread, so when 133;B arrives on the PTY thread the pane may still
    /// hold the previous folder. The suggestion must be computed after the folder moved.
    /// </summary>
    [Fact]
    public void PromptEnded_AfterCd_UsesNewFolder()
    {
        var code = Directory.CreateDirectory(Path.Combine(TempDir, "code")).FullName;
        var rust = Directory.CreateDirectory(Path.Combine(TempDir, "rust")).FullName;
        RecordTimes("git status", code, 3);
        RecordTimes("cargo build", rust, 3);

        var settings = new Settings(TempFile("settings.json"));
        var shell = new ShellChannel(notifications, settings, code, _ => { }, () => { });
        shell.IsIntegrationRequested = true;
        shell.NoteReportedDirectory(code);
        var posted = new Queue<Action>();
        var reports = new ShellReports(
            shell,
            new TerminalEventBus(),
            notifications,
            posted.Enqueue
        );
        var pane = CreatePane(() => shell.WorkingDirectory, posted);
        reports.Attach(pane.Parser.Osc);

        var uri = "file://localhost/" + rust.Replace('\\', '/');
        pane.Output($"\x1b]7;{uri}\a" + "PS> " + promptEnd);
        pane.DrainUiThread();

        settings.Flush();
        Assert.Equal(rust, shell.WorkingDirectory);
        Assert.Equal(("cargo build", 4, 0), pane.State.Read());
    }

    [Fact]
    public void Candidates_ListsThisFoldersCommandsBestFirst()
    {
        var pane = PaneAtCodePrompt();

        Assert.Equal(["git status", "npm test"], pane.Suggestions.Candidates(8));
    }
}

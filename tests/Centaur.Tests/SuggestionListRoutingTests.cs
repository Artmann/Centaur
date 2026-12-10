using System.Text;
using Avalonia.Input;
using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The keys that drive the picker list, routed the way <see cref="TerminalControl"/> routes
/// them: the shortcut table first, and whatever it declines encoded for the shell.
/// </summary>
public class SuggestionListRoutingTests : TempDirectory
{
    const string promptEnd = "\x1b]133;B\a";

    readonly CommandHistory history = new();
    readonly RecordingNotifications notifications = new();
    readonly VtParser parser;
    readonly SuggestionState ghost = new();
    readonly InlineSuggestions suggestions;
    readonly TerminalInput input;
    readonly KeyShortcutTable shortcuts;
    readonly List<byte[]> sent = [];
    readonly object bufferLock = new();
    readonly Queue<Action> posted = new();

    public SuggestionListRoutingTests()
    {
        var theme = CatppuccinThemes.Macchiato;
        parser = new VtParser(new ScreenBuffer(80, 24, theme), theme);
        suggestions = new InlineSuggestions(ghost, parser, bufferLock, () => { }, () => @"C:\Code")
        {
            Provider = new SuggestionExtension(history, notifications, TempFile("ps.txt")),
            Post = posted.Enqueue,
        };
        parser.Osc.PromptEnded += suggestions.NotePromptEnded;

        var settings = new Settings(TempFile("settings.json"));
        var shell = new ShellChannel(notifications, settings, @"C:\Code", _ => { }, () => { });
        input = new TerminalInput(shell, suggestions, new TerminalEventBus(), parser)
        {
            Send = sent.Add,
        };
        shortcuts = input.AddSuggestionKeys(new KeyShortcutTable());

        Record("git status", 3);
        Record("git push", 2);
        Record("npm test", 1);

        Output(@"PS C:\Code> " + promptEnd);
        Drain();
    }

    // Runs what the pane posted to the UI thread.
    void Drain()
    {
        while (posted.Count > 0)
        {
            posted.Dequeue()();
        }
    }

    void Record(string command, int times)
    {
        for (var i = 0; i < times; i++)
        {
            history.Record(command, @"C:\Code");
        }
    }

    void Output(string text)
    {
        lock (bufferLock)
        {
            parser.Process(Encoding.UTF8.GetBytes(text));
            suggestions.NoteParsedOutput();
        }
    }

    // OnKeyDown, minus Avalonia: a shortcut that claims the key wins, otherwise its bytes go
    // to the shell.
    void Press(Key key)
    {
        if (shortcuts.TryHandle(key, KeyModifiers.None))
        {
            return;
        }

        var bytes = input.Encode(key, KeyModifiers.None);
        if (bytes != null)
        {
            sent.Add(bytes);
        }
    }

    string Sent() => string.Concat(sent.Select(b => Encoding.UTF8.GetString(b)));

    [Fact]
    public void Down_WithoutGhost_FallsThroughToShell()
    {
        ghost.Clear();

        Press(Key.Down);

        Assert.False(suggestions.List.IsOpen);
        Assert.Equal("\x1b[B", Sent());
    }

    [Fact]
    public void Down_WithGhost_OpensList_AndSendsNothing()
    {
        Press(Key.Down);

        var list = suggestions.List.Read();
        Assert.True(list.IsOpen);
        Assert.Equal(["git status", "git push", "npm test"], list.Items);
        Assert.Equal("git status", list.SelectedItem);
        Assert.Equal((12, 0), (list.AnchorColumn, list.AnchorRow));
        Assert.Empty(sent);
    }

    [Fact]
    public void Moving_TheSelection_MovesTheGhost()
    {
        Press(Key.Down);
        Press(Key.Down);

        Assert.Equal("git push", suggestions.List.Read().SelectedItem);
        Assert.Equal(("git push", 12, 0), ghost.Read());

        Press(Key.Up);

        Assert.Equal(("git status", 12, 0), ghost.Read());
        Assert.Empty(sent);
    }

    [Fact]
    public void Enter_InsertsRemainder_WithoutRunning()
    {
        suggestions.NoteTypedText("git");
        Output("git");
        Press(Key.Down);
        Press(Key.Down);

        Press(Key.Enter);

        Assert.Equal(" push", Sent());
        Assert.DoesNotContain('\r', Sent());
        Assert.False(suggestions.List.IsOpen);
        Assert.Null(ghost.Read().text);
    }

    [Fact]
    public void Tab_InsertsRemainder_LikeEnter()
    {
        Press(Key.Down);
        Press(Key.Down);
        Press(Key.Down);

        Press(Key.Tab);

        Assert.Equal("npm test", Sent());
        Assert.False(suggestions.List.IsOpen);
    }

    [Fact]
    public void Esc_ClosesAndSendsNothing()
    {
        Press(Key.Down);
        Press(Key.Down);

        Press(Key.Escape);

        Assert.False(suggestions.List.IsOpen);
        Assert.Empty(sent);
        Assert.Equal(("git status", 12, 0), ghost.Read());
    }

    [Fact]
    public void Backspace_ClosesListAndReachesShell()
    {
        Press(Key.Down);

        Press(Key.Back);

        Assert.False(suggestions.List.IsOpen);
        Assert.Equal("\x7f", Sent());
    }

    [Fact]
    public void Typing_RefiltersTheList_AndKeepsTheGhostInStep()
    {
        Press(Key.Down);

        suggestions.NoteTypedText("g");
        Output("g");

        var list = suggestions.List.Read();
        Assert.Equal(["git status", "git push"], list.Items);
        Assert.Equal(("it status", 13, 0), ghost.Read());
        Assert.True(list.IsOpen);

        suggestions.NoteTypedText("x");

        Assert.False(suggestions.List.IsOpen);
    }

    [Fact]
    public void TypedSpace_StillCompletes_AfterTheShellEchoesIt()
    {
        Output("git ");
        suggestions.NoteTypedText("p");

        Assert.Equal(("ush", 17, 0), ghost.Read());
    }

    [Fact]
    public void Enter_WhenSelectionNoLongerExtendsTheLine_SendsNothing()
    {
        Press(Key.Down);
        Press(Key.Down);

        // The shell echoed something the pane was never told was typed - a paste, say - so
        // the selected command no longer extends what is on the line.
        Output("npm");
        Press(Key.Enter);

        Assert.Empty(sent);
        Assert.False(suggestions.List.IsOpen);
    }

    [Fact]
    public void PromptEnded_ClosesTheList()
    {
        Press(Key.Down);

        Output("\r\n" + @"PS C:\Code> " + promptEnd);

        Assert.False(suggestions.List.IsOpen);
    }

    [Fact]
    public void Submit_ClosesTheList()
    {
        Press(Key.Down);

        suggestions.NoteCommandSubmitted();

        Assert.False(suggestions.List.IsOpen);
    }

    [Fact]
    public void AlternateScreen_ClosesTheList()
    {
        Press(Key.Down);

        Output("\x1b[?1049h");

        Assert.False(suggestions.List.IsOpen);
        Assert.Null(ghost.Read().text);
    }

    [Fact]
    public void Enter_WithListClosed_ReachesShell()
    {
        Press(Key.Enter);

        Assert.Equal("\r", Sent());
    }

    [Fact]
    public void Down_OnAOneRowPane_FallsThroughToShell()
    {
        lock (bufferLock)
        {
            parser.Resize(80, 1);
        }

        Press(Key.Down);

        Assert.False(suggestions.List.IsOpen);
        Assert.Equal("[B", Sent());
    }

    [Fact]
    public void ReverseSearchRun_ThenNextEmptyPrompt_ShowsTheFolderGhost()
    {
        // Typed at the prompt first, then Ctrl+R picked a command and ran it.
        suggestions.NoteTypedText("n");
        Output("n");
        input.RunCommand("npm test");

        Output("\r\n" + @"PS C:\Code> " + promptEnd);
        Drain();

        Assert.Equal("npm test\r", Sent());
        Assert.Equal(("git status", 12, 1), ghost.Read());
    }
}

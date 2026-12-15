using System.Text;
using Avalonia.Input;
using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class ShellChannelFolderTests : TempDirectory
{
    readonly RecordingNotifications notifications = new();
    readonly TerminalEventBus events = new();
    readonly List<CommandSubmittedEvent> published = [];
    readonly Settings settings;

    public ShellChannelFolderTests()
    {
        settings = new Settings(TempFile("settings.json"));
        events.Subscribe<CommandSubmittedEvent>(published.Add);
    }

    // Changing folder writes settings.json in the background.
    protected override void BeforeDelete() => settings.Flush();

    ShellChannel CreateShell(string? folder) =>
        new(notifications, settings, folder, _ => { }, () => { });

    string MakeFolder(params string[] parts)
    {
        var path = Path.Combine([TempDir, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    // Types `command` after a "PS> " prompt and presses Enter, the way a pane would.
    static void PressEnterAfterTyping(ShellChannel shell, ITerminalEvents bus, string command)
    {
        var theme = CatppuccinThemes.Macchiato;
        var parser = new VtParser(new ScreenBuffer(80, 24, theme), theme);
        var suggestions = new InlineSuggestions(
            new SuggestionState(),
            parser,
            new object(),
            () => { },
            () => shell.WorkingDirectory
        );
        var input = new TerminalInput(shell, suggestions, bus, parser);

        parser.Process(Encoding.ASCII.GetBytes("PS> "));
        suggestions.NoteParsedOutput();
        parser.Process(Encoding.ASCII.GetBytes(command));

        input.Encode(Key.Enter, KeyModifiers.None);
    }

    [Fact]
    public void Recorded_CdCommand_UsesFolderItRanIn()
    {
        var shell = CreateShell(@"C:\Code");
        shell.IsIntegrationRequested = true;
        shell.NoteReportedDirectory(@"C:\Code");
        // Model the UI dispatcher: the PTY thread only queues, and the queue drains later in
        // the order things were posted.
        var queue = new Queue<Action>();
        var reports = new ShellReports(shell, events, notifications, queue.Enqueue);

        // The script emits 633;E for the command, then OSC 7 for where it landed.
        reports.OnCommandReported("cd centaur");
        reports.OnWorkingDirectoryReported(@"C:\Code\centaur");
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }

        var recorded = Assert.Single(published);
        Assert.Equal("cd centaur", recorded.Command);
        Assert.Equal(@"C:\Code", recorded.Directory);
        Assert.Equal(@"C:\Code\centaur", shell.WorkingDirectory);
    }

    /// <summary>A program run inside a plain shell - vim, a WSL shell, ssh - may send its own
    /// OSC 7. Only the integration script speaks for the pane's folder.</summary>
    [Fact]
    public void Reports_FolderFromShellWithoutIntegration_IsIgnored()
    {
        var shell = CreateShell(@"C:\Code");
        var reports = new ShellReports(shell, events, notifications, action => action());

        reports.OnWorkingDirectoryReported(@"\\server\share");

        Assert.False(shell.IsIntegrated);
        Assert.Equal(@"C:\Code", shell.WorkingDirectory);
    }

    [Fact]
    public void Reports_FolderFromIntegratedShell_MovesPane()
    {
        var shell = CreateShell(@"C:\Code");
        shell.IsIntegrationRequested = true;
        var reports = new ShellReports(shell, events, notifications, action => action());

        reports.OnWorkingDirectoryReported(@"C:\Code\centaur");

        Assert.True(shell.IsIntegrated);
        Assert.Equal(@"C:\Code\centaur", shell.WorkingDirectory);
    }

    [Fact]
    public void Reports_IgnoreBlankCommand()
    {
        var shell = CreateShell(@"C:\Code");
        var reports = new ShellReports(shell, events, notifications, action => action());

        reports.OnCommandReported("");
        reports.OnCommandReported("   ");

        Assert.Empty(published);
    }

    [Fact]
    public void Integrated_EnterDoesNotPublish()
    {
        var folder = MakeFolder("pane");
        var shell = CreateShell(folder);
        shell.NoteReportedDirectory(folder);

        PressEnterAfterTyping(shell, events, "git status");

        Assert.True(shell.IsIntegrated);
        Assert.Empty(published);
    }

    [Fact]
    public void NotIntegrated_EnterPublishesWithPaneFolder()
    {
        var folder = MakeFolder("pane");
        var shell = CreateShell(folder);

        PressEnterAfterTyping(shell, events, "git status");

        Assert.False(shell.IsIntegrated);
        var recorded = Assert.Single(published);
        Assert.Equal("git status", recorded.Command);
        Assert.Equal(folder, recorded.Directory);
    }

    [Fact]
    public void Tracker_ResolvesAgainstPaneFolder_NotLastFolder()
    {
        var pane = MakeFolder("a");
        var sub = MakeFolder("a", "sub");
        settings.LastFolder = MakeFolder("b");
        var shell = CreateShell(pane);

        shell.NoteCommandSubmitted("cd sub");

        Assert.Equal(sub, shell.WorkingDirectory);
    }

    /// <summary>LastFolder is whichever pane moved last, so a pane that does not know its own
    /// folder must not borrow it.</summary>
    [Fact]
    public void Tracker_UnknownPaneFolder_DoesNotUseLastFolder()
    {
        settings.LastFolder = MakeFolder("b");
        MakeFolder("b", "sub");
        var shell = CreateShell(null);

        shell.NoteCommandSubmitted("cd sub");

        Assert.Null(shell.WorkingDirectory);
    }

    [Fact]
    public void Integrated_CommandSubmittedDoesNotGuess()
    {
        var pane = MakeFolder("a");
        MakeFolder("a", "sub");
        var shell = CreateShell(pane);
        shell.NoteReportedDirectory(pane);

        shell.NoteCommandSubmitted("cd sub");

        Assert.Equal(pane, shell.WorkingDirectory);
    }

    [Fact]
    public void TwoPanes_KeepSeparateFolders()
    {
        var left = MakeFolder("left");
        var leftSub = MakeFolder("left", "sub");
        var right = MakeFolder("right");
        var rightSub = MakeFolder("right", "sub");
        var leftShell = CreateShell(left);
        var rightShell = CreateShell(right);

        leftShell.NoteCommandSubmitted("cd sub");
        rightShell.NoteCommandSubmitted("cd sub");

        Assert.Equal(leftSub, leftShell.WorkingDirectory);
        Assert.Equal(rightSub, rightShell.WorkingDirectory);

        leftShell.NoteReportedDirectory(left);

        Assert.Equal(left, leftShell.WorkingDirectory);
        Assert.Equal(rightSub, rightShell.WorkingDirectory);
    }

    [Fact]
    public void ReportedDirectory_UpdatesLastFolder()
    {
        var shell = CreateShell(@"C:\Code");
        var changes = 0;
        shell.WorkingDirectoryChanged += () => changes++;

        shell.NoteReportedDirectory(@"C:\Code\centaur");

        Assert.Equal(@"C:\Code\centaur", shell.WorkingDirectory);
        Assert.Equal(@"C:\Code\centaur", settings.LastFolder);
        Assert.True(shell.IsIntegrated);
        Assert.Equal(1, changes);

        // Every prompt reports the folder; staying put is not a change.
        shell.NoteReportedDirectory(@"C:\Code\centaur");
        Assert.Equal(1, changes);
    }

    [Fact]
    public void MissingIntegration_NotRequested_ShowsNothing()
    {
        var shell = CreateShell(@"C:\Code");
        var reports = new ShellReports(shell, events, notifications, action => action());

        Assert.False(reports.WarnIfIntegrationMissing());
        Assert.Empty(notifications.Shown);
    }
}

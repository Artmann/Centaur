using Avalonia.Layout;
using Centaur.App;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// Saved tabs and panes, proven against the real app: each test starts Centaur.App.exe on a
/// seeded layout, does to it what a user, a crash or a Windows restart would, and reads back
/// what was saved - and, where it matters, starts it again to see the layout come back.
/// </summary>
[Collection(nameof(SessionPersistenceE2ETests))]
public class SessionPersistenceE2ETests : TempDirectory
{
    // Two tabs: "Beta" holding one pane, then "Alpha" split left/right with its right half
    // split top/bottom. Four panes, each in a folder of its own. Alpha is the active tab, and a
    // pane's shell only starts once it is on screen, so opening it starts three shells.
    const int seededPanes = 4;
    const int shellsOnOpen = 3;
    const string seededShape = "Beta[d] Alpha[H(a,V(b,c))]";

    /// <summary>Long enough after a pane closes for an ordinary debounced save to have run.</summary>
    static readonly TimeSpan pastTheDebounce = SessionAutosave.Debounce + TimeSpan.FromSeconds(1);

    readonly string configDir;

    public SessionPersistenceE2ETests()
    {
        configDir = TempFile("config");
        RunningCentaur.PrepareConfig(configDir);
    }

    string SessionPath => Path.Combine(configDir, "session.json");

    [Fact]
    public async Task ClosingTheWindow_KeepsEveryTabSplitAndFolder()
    {
        Seed(SessionPath);

        using (var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen))
        {
            await app.CloseAsync();
        }

        Assert.Equal(seededShape, Shape(RunningCentaur.ReadSession(configDir)));
        Assert.Equal(0.3, RunningCentaur.ReadSession(configDir).Tabs[1].Root.Ratio, 0.05);
        Assert.Equal(1, RunningCentaur.ReadSession(configDir).ActiveTabIndex);
        await AssertReopensWithSeededPanes();
    }

    /// <summary>The restart that lost everything: the shells die first, each takes its pane
    /// with it, and the last one takes the window.</summary>
    [Fact]
    public async Task ShellsKilledBeforeCentaur_AsInAWindowsRestart_LoseNothing()
    {
        Seed(SessionPath);

        using (var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen))
        {
            await app.KillShellsUntilTheWindowClosesAsync(pastTheDebounce);
        }

        Assert.Equal(seededShape, Shape(RunningCentaur.ReadSession(configDir)));
        await AssertReopensWithSeededPanes();
    }

    /// <summary>The same restart, with the shells dying all at once rather than one by one.</summary>
    [Fact]
    public async Task ShellsKilledTogether_LoseNothing()
    {
        Seed(SessionPath);

        using (var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen))
        {
            await app.KillShellsUntilTheWindowClosesAsync(TimeSpan.Zero);
        }

        Assert.Equal(seededShape, Shape(RunningCentaur.ReadSession(configDir)));
    }

    [Fact]
    public async Task ShutdownMessageThenShellsKilled_LoseNothing()
    {
        Seed(SessionPath);

        using (var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen))
        {
            app.SendQueryEndSession();
            await app.KillShellsUntilTheWindowClosesAsync(pastTheDebounce);
        }

        Assert.Equal(seededShape, Shape(RunningCentaur.ReadSession(configDir)));
        await AssertReopensWithSeededPanes();
    }

    /// <summary>Nothing runs on a crash or a power cut, so a change has to be on disk well
    /// before then.</summary>
    [Fact]
    public async Task Crash_KeepsAChangeMadeASecondEarlier()
    {
        Seed(SessionPath);

        using (var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen))
        {
            app.MoveWindow(137, 91, 1000, 700);
            await RunningCentaur.WaitUntilAsync(
                () => RunningCentaur.ReadSession(configDir).WindowX == 137,
                TimeSpan.FromSeconds(5),
                () => "the moved window was never saved"
            );
            await app.CrashAsync();
        }

        var session = RunningCentaur.ReadSession(configDir);
        Assert.Equal(137, session.WindowX);
        Assert.Equal(91, session.WindowY);
        Assert.Equal(seededShape, Shape(session));
    }

    /// <summary>The other side of the grace period: a pane whose shell really did exit is
    /// dropped once Centaur has outlived it, rather than coming back forever.</summary>
    [Fact]
    public async Task PaneWhoseShellExited_IsDroppedOnceCentaurOutlivesIt()
    {
        Seed(SessionPath);

        using var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen);
        app.KillOneShell();
        await app.WaitForShellsAsync(shellsOnOpen - 1);
        await Task.Delay(pastTheDebounce);

        // Still there after an ordinary save would have run: during a shutdown, this is the
        // moment the rest of the session is still to die.
        Assert.Equal(seededPanes, PaneCount(RunningCentaur.ReadSession(configDir)));

        await RunningCentaur.WaitUntilAsync(
            () => PaneCount(RunningCentaur.ReadSession(configDir)) == seededPanes - 1,
            SessionAutosave.ShellExitGrace + TimeSpan.FromSeconds(5),
            () => "the closed pane was never dropped from the saved session"
        );
        await app.CloseAsync();

        Assert.Equal(seededPanes - 1, PaneCount(RunningCentaur.ReadSession(configDir)));
    }

    [Fact]
    public async Task DamagedSessionFile_IsRestoredFromTheBackup()
    {
        File.WriteAllText(SessionPath, """{ "Tabs": [ { "Title": "Alp""");
        Seed(SessionPath + ".bak");

        using (var app = await RunningCentaur.StartAsync(configDir, shellsOnOpen))
        {
            await app.CloseAsync();
        }

        Assert.Equal(seededShape, Shape(RunningCentaur.ReadSession(configDir)));
        Assert.Single(Directory.GetFiles(configDir, "session.json.unreadable-*"));
    }

    async Task AssertReopensWithSeededPanes()
    {
        using var again = await RunningCentaur.StartAsync(configDir, shellsOnOpen);
        Assert.Equal(shellsOnOpen, again.Shells().Count);
        await again.CloseAsync();
    }

    void Seed(string path)
    {
        new SessionStore(path)
        {
            Data = new SessionData
            {
                ActiveTabIndex = 1,
                WindowX = 60,
                WindowY = 60,
                WindowWidth = 1100,
                WindowHeight = 700,
                Tabs =
                [
                    new SessionTab { Title = "Beta", Root = Leaf("d") },
                    new SessionTab { Title = "Alpha", Root = AlphaLayout() },
                ],
            },
        }.Save();
    }

    /// <summary>Left a, right split top b / bottom c, at a 0.3 ratio.</summary>
    SessionNode AlphaLayout() =>
        new()
        {
            IsSplit = true,
            Orientation = Orientation.Horizontal,
            Ratio = 0.3,
            First = Leaf("a"),
            Second = new SessionNode
            {
                IsSplit = true,
                Orientation = Orientation.Vertical,
                First = Leaf("b"),
                Second = Leaf("c"),
            },
        };

    SessionNode Leaf(string folder)
    {
        var dir = Path.Combine(TempDir, folder);
        Directory.CreateDirectory(dir);
        return new SessionNode { WorkingDirectory = dir };
    }

    /// <summary>Tab titles, split directions and the last folder name of each pane, in order.</summary>
    static string Shape(SessionData data) =>
        string.Join(' ', data.Tabs.Select(t => $"{t.Title}[{Shape(t.Root)}]"));

    static string Shape(SessionNode node) =>
        node.IsSplit
            ? $"{(node.Orientation == Orientation.Horizontal ? 'H' : 'V')}({Shape(node.First!)},{Shape(node.Second!)})"
            : Path.GetFileName(node.WorkingDirectory?.TrimEnd('\\', '/') ?? "?");

    static int PaneCount(SessionData data) => data.Tabs.Sum(t => PaneCount(t.Root));

    static int PaneCount(SessionNode node) =>
        node.IsSplit ? PaneCount(node.First!) + PaneCount(node.Second!) : 1;
}

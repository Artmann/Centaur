using Avalonia.Layout;
using Centaur.App;
using Xunit;

namespace Centaur.Tests;

public class SessionStoreTests : TempDirectory
{
    [Fact]
    public void Load_MissingFile_UsesDefaults()
    {
        var store = new SessionStore(TempFile("missing.json"));
        store.Load();

        Assert.Empty(store.Data.Tabs);
        Assert.Equal(1280, store.Data.WindowWidth);
        Assert.Equal(800, store.Data.WindowHeight);
        Assert.False(store.Data.WindowMaximized);
    }

    [Fact]
    public void Save_And_Load_RoundTrips()
    {
        var path = TempFile("session.json");
        var store = new SessionStore(path) { Data = SplitTabSession() };
        store.Save();

        var loaded = new SessionStore(path);
        loaded.Load();

        AssertMatchesSplitTabSession(loaded.Data);
    }

    /// <summary>One maximized window holding a single tab split horizontally in two — every
    /// field the store persists, each with a value distinguishable from its default.</summary>
    static SessionData SplitTabSession() =>
        new()
        {
            ActiveTabIndex = 1,
            WindowX = 10,
            WindowY = 20,
            WindowWidth = 1600,
            WindowHeight = 900,
            WindowMaximized = true,
            Tabs =
            [
                new SessionTab
                {
                    Title = "Tab 1",
                    Root = new SessionNode
                    {
                        IsSplit = true,
                        Orientation = Orientation.Horizontal,
                        Ratio = 0.35,
                        First = new SessionNode { IsSplit = false, WorkingDirectory = @"C:\a" },
                        Second = new SessionNode { IsSplit = false, WorkingDirectory = @"C:\b" },
                    },
                },
            ],
        };

    static void AssertMatchesSplitTabSession(SessionData data)
    {
        Assert.Equal(1, data.ActiveTabIndex);
        Assert.Equal(10, data.WindowX);
        Assert.Equal(20, data.WindowY);
        Assert.Equal(1600, data.WindowWidth);
        Assert.Equal(900, data.WindowHeight);
        Assert.True(data.WindowMaximized);
        Assert.Single(data.Tabs);

        var root = data.Tabs[0].Root;
        Assert.Equal("Tab 1", data.Tabs[0].Title);
        Assert.True(root.IsSplit);
        Assert.Equal(Orientation.Horizontal, root.Orientation);
        Assert.Equal(0.35, root.Ratio);
        Assert.Equal(@"C:\a", root.First!.WorkingDirectory);
        Assert.Equal(@"C:\b", root.Second!.WorkingDirectory);
    }

    [Fact]
    public void Load_CorruptFileAndNoBackup_UsesDefaultsAndSaysWhereTheCopyWent()
    {
        var path = TempFile("session.json");
        File.WriteAllText(path, "not valid json {{{");

        var store = new SessionStore(path);
        var warning = store.Load();

        Assert.Empty(store.Data.Tabs);
        Assert.Equal(1280, store.Data.WindowWidth);
        var copy = Assert.Single(Directory.GetFiles(TempDir, "session.json.unreadable-*"));
        Assert.Equal("not valid json {{{", File.ReadAllText(copy));
        Assert.NotNull(warning);
        Assert.Contains(copy, warning);
    }

    [Fact]
    public void Load_ReadableFile_HasNothingToReport()
    {
        var path = TempFile("session.json");
        new SessionStore(path) { Data = SplitTabSession() }.Save();

        Assert.Null(new SessionStore(path).Load());
    }

    [Fact]
    public void Save_KeepsThePreviousVersionAsABackup()
    {
        var path = TempFile("session.json");
        var store = new SessionStore(path) { Data = SplitTabSession() };
        store.Save();
        store.Data = new SessionData();
        store.Save();

        Assert.True(File.Exists(path + ".bak"));
        var backup = new SessionStore(path + ".bak");
        backup.Load();
        AssertMatchesSplitTabSession(backup.Data);
    }

    [Theory]
    [InlineData("not valid json {{{")]
    [InlineData("")]
    [InlineData("null")]
    public void Load_UnreadableFile_FallsBackToTheBackup(string damaged)
    {
        var path = TempFile("session.json");
        var store = new SessionStore(path) { Data = SplitTabSession() };
        store.Save();
        store.Save();
        File.WriteAllText(path, damaged);

        var loaded = new SessionStore(path);
        var warning = loaded.Load();

        AssertMatchesSplitTabSession(loaded.Data);
        Assert.NotNull(warning);
        Assert.Contains("backup", warning, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Once the backup has been used, it goes back in place. Otherwise the damaged file
    /// stays put until the next change, every start reports it again, and the first save moves
    /// it into the .bak slot over the only good copy.</summary>
    [Fact]
    public void Load_AfterRecoveringFromTheBackup_PutsTheGoodCopyBackInPlace()
    {
        var path = TempFile("session.json");
        var store = new SessionStore(path) { Data = SplitTabSession() };
        store.Save();
        store.Save();
        File.WriteAllText(path, "not valid json {{{");

        new SessionStore(path).Load();
        var again = new SessionStore(path);

        Assert.Null(again.Load());
        AssertMatchesSplitTabSession(again.Data);
        Assert.Single(Directory.GetFiles(TempDir, "session.json.unreadable-*"));
    }

    /// <summary>Deleting session.json is how a user asks for a fresh start; the backup must not
    /// bring the old layout back behind their back.</summary>
    [Fact]
    public void Load_DeletedFile_DoesNotResurrectTheBackup()
    {
        var path = TempFile("session.json");
        var store = new SessionStore(path) { Data = SplitTabSession() };
        store.Save();
        store.Save();
        File.Delete(path);

        var loaded = new SessionStore(path);

        Assert.Null(loaded.Load());
        Assert.Empty(loaded.Data.Tabs);
    }

    [Fact]
    public void Load_MissingTabList_IsTreatedAsNoTabs()
    {
        var path = TempFile("session.json");
        File.WriteAllText(path, """{ "Tabs": null, "ActiveTabIndex": 0 }""");

        var store = new SessionStore(path);
        store.Load();

        Assert.NotNull(store.Data.Tabs);
        Assert.Empty(store.Data.Tabs);
    }

    [Fact]
    public void KeepCopy_SetsTheCurrentFileAsideForTheUser()
    {
        var path = TempFile("session.json");
        new SessionStore(path) { Data = SplitTabSession() }.Save();

        var copy = new SessionStore(path).KeepCopy("unrestorable");

        Assert.NotNull(copy);
        Assert.StartsWith(path + ".unrestorable-", copy);
        var kept = new SessionStore(copy);
        kept.Load();
        AssertMatchesSplitTabSession(kept.Data);
    }
}

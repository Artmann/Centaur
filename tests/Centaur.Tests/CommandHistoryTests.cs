using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class CommandHistoryTests : TempDirectory
{
    static readonly DateTime t0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Record_SameCommandAndFolder_IncrementsCountAndStampsTime()
    {
        var now = t0;
        var history = new CommandHistory(clock: () => now);
        history.Record("claude", @"C:\Code\centaur");
        now = t0.AddMinutes(5);
        history.Record("claude", @"C:\Code\centaur");

        var entry = Assert.Single(history.Entries);
        Assert.Equal(2, entry.Count);
        Assert.Equal(t0.AddMinutes(5), entry.LastUsed);
    }

    [Fact]
    public void Record_SameCommandOtherFolder_IsSeparateEntry()
    {
        var history = new CommandHistory();
        history.Record("claude", @"C:\Code");
        history.Record("claude", @"C:\Code");

        Assert.Equal(2, history.Entries.Count);
        Assert.Single(history.GetAll());
    }

    [Fact]
    public void Record_FolderSpellings_AreOneFolder()
    {
        var history = new CommandHistory();
        history.Record("x", @"C:\Code");
        history.Record("x", @"c:\code\");
        history.Record("x", "C:/Code");

        var entry = Assert.Single(history.Entries);
        Assert.Equal(3, entry.Count);
    }

    [Fact]
    public void Record_CommandMatchIsCaseInsensitive_KeepsLatestSpelling()
    {
        var history = new CommandHistory();
        history.Record("Git Add .", @"C:\Code");
        history.Record("git add .", @"C:\Code");

        var entry = Assert.Single(history.Entries);
        Assert.Equal("git add .", entry.Command);
        Assert.Equal(2, entry.Count);
    }

    [Fact]
    public void Record_Blank_IsIgnored()
    {
        var history = new CommandHistory();
        history.Record("", null);
        history.Record("  ", @"C:\Code");

        Assert.Empty(history.Entries);
    }

    [Fact]
    public void Record_OverCap_EvictsLowestScore()
    {
        var now = t0.AddYears(-1);
        var history = new CommandHistory(clock: () => now);
        history.Record("old", null);
        now = t0;
        for (var i = 0; i < 4999; i++)
        {
            history.Record($"command-{i}", null);
        }

        Assert.Equal(5000, history.Entries.Count);
        history.Record("new", null);

        Assert.Equal(5000, history.Entries.Count);
        Assert.DoesNotContain(history.Entries, e => e.Command == "old");
        Assert.Contains(history.Entries, e => e.Command == "new");
    }

    [Fact]
    public void Record_OverCap_UsesHalfLifeScore()
    {
        var now = t0.AddDays(-20);
        var history = new CommandHistory(clock: () => now);
        for (var i = 0; i < 4; i++)
        {
            history.Record("frequent-but-stale", null);
        }

        now = t0.AddDays(-2);
        history.Record("recent-once", null);
        now = t0;
        for (var i = 0; i < 4998; i++)
        {
            history.Record($"command-{i}", null);
        }

        history.Record("new", null);

        Assert.Equal(5000, history.Entries.Count);
        Assert.Contains(history.Entries, e => e.Command == "frequent-but-stale");
        Assert.DoesNotContain(history.Entries, e => e.Command == "recent-once");
    }

    [Fact]
    public void Load_OldStringArrayFile_MigratesInOrder()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(filePath, "[\"a\",\"b\",\"c\"]");

        var history = new CommandHistory(filePath, clock: () => t0);
        history.Load();

        var entries = history.Entries;
        Assert.Equal(3, entries.Count);
        Assert.All(
            entries,
            e =>
            {
                Assert.Null(e.Directory);
                Assert.Equal(1, e.Count);
            }
        );
        Assert.True(entries[0].LastUsed < entries[1].LastUsed);
        Assert.True(entries[1].LastUsed < entries[2].LastUsed);
        Assert.Equal(["a", "b", "c"], history.GetAll());
        Assert.False(history.ImportedPowerShellHistory);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsEntriesAndImportFlag()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        var history1 = new CommandHistory(filePath, clock: () => t0);
        history1.Record("git add .", @"C:\Code");
        history1.Record("git add .", @"C:\Code");
        history1.Record("ls", null);
        history1.ImportedPowerShellHistory = true;
        history1.Save();

        var history2 = new CommandHistory(filePath);
        history2.Load();

        Assert.Equal(history1.Entries, history2.Entries);
        Assert.True(history2.ImportedPowerShellHistory);
    }

    [Fact]
    public void Load_CorruptFile_ReportsErrorAndStartsEmpty()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(filePath, "not valid json {{{");
        Exception? reported = null;

        var history = new CommandHistory(filePath, ex => reported = ex);
        history.Load();

        Assert.NotNull(reported);
        Assert.Empty(history.Entries);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("C:/Code/", @"C:\Code")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData("C:/", @"C:\")]
    public void NormalizeDirectory_Cases(string? input, string? expected)
    {
        Assert.Equal(expected, CommandHistory.NormalizeDirectory(input));
    }

    [Fact]
    public void FindMatch_ReturnsMostRecentMatchingCommand()
    {
        var history = new CommandHistory();
        history.Record("git add .", null);
        history.Record("git commit", null);

        var match = history.FindMatch("gi");

        Assert.Equal("git commit", match);
    }

    [Fact]
    public void FindMatch_ReturnsNull_WhenNoMatch()
    {
        var history = new CommandHistory();
        history.Record("git add .", null);

        Assert.Null(history.FindMatch("xyz"));
    }

    [Fact]
    public void FindMatch_ReturnsNull_ForEmptyPrefix()
    {
        var history = new CommandHistory();
        history.Record("git add .", null);

        Assert.Null(history.FindMatch(""));
        Assert.Null(history.FindMatch("  "));
    }

    [Fact]
    public void FindMatch_IsCaseInsensitive()
    {
        var history = new CommandHistory();
        history.Record("Git Add .", null);

        Assert.Equal("Git Add .", history.FindMatch("git"));
    }

    [Fact]
    public void FindMatch_SkipsExactMatch()
    {
        var history = new CommandHistory();
        history.Record("git", null);

        Assert.Null(history.FindMatch("git"));
    }

    [Fact]
    public void Record_ReRecordedCommand_MovesToNewestInGetAll()
    {
        var history = new CommandHistory();
        history.Record("a", null);
        history.Record("b", null);
        history.Record("a", null);

        var all = history.GetAll();
        Assert.Equal(2, all.Count);
        Assert.Equal("b", all[0]);
        Assert.Equal("a", all[1]);
    }

    [Fact]
    public void Record_IgnoresEmptyOrWhitespace_ForGetAll()
    {
        var history = new CommandHistory();
        history.Record("", null);
        history.Record("  ", null);

        Assert.Empty(history.GetAll());
    }

    [Fact]
    public void Load_HandlesMissingFile()
    {
        var filePath = Path.Combine(TempDir, "nonexistent.json");

        var history = new CommandHistory(filePath);
        history.Load(); // should not throw

        Assert.Empty(history.GetAll());
    }

    [Fact]
    public void GetAll_DeduplicatesCaseInsensitively()
    {
        var history = new CommandHistory();
        history.Record("Git Add .", null);
        history.Record("git add .", null);

        var all = history.GetAll();
        Assert.Single(all);
        Assert.Equal("git add .", all[0]);
    }
}

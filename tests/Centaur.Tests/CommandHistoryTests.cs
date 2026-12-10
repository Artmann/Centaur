using System.Globalization;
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

    [Theory]
    [InlineData("echo a\nb")]
    [InlineData("echo a\r\nb")]
    [InlineData("echo a\r")]
    public void Record_MultiLine_IsIgnored(string command)
    {
        var history = new CommandHistory();
        history.Record(command, @"C:\Code");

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
    public void Load_CorruptFile_SetsItAsideAndStartsEmpty()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(filePath, "not valid json {{{");
        var history = new CommandHistory(filePath, clock: () => t0);

        var error = Assert.Throws<HistoryLoadException>(history.Load);

        Assert.Empty(history.Entries);
        Assert.True(history.LoadFailed);
        Assert.False(history.ImportedPowerShellHistory);
        var copy = Assert.Single(Directory.GetFiles(TempDir, "history.json.unreadable-*"));
        Assert.Equal(
            "history.json.unreadable-"
                + t0.ToLocalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            Path.GetFileName(copy)
        );
        Assert.Equal("not valid json {{{", File.ReadAllText(copy));
        Assert.Equal("not valid json {{{", File.ReadAllText(filePath));
        Assert.Contains(copy, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("..", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_CorruptFile_SavingAfterwardsKeepsTheCopy()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(filePath, "not valid json {{{");
        var history = new CommandHistory(filePath, clock: () => t0);
        Assert.Throws<HistoryLoadException>(history.Load);

        history.Record("ls", null);
        history.Save();

        var copy = Assert.Single(Directory.GetFiles(TempDir, "history.json.unreadable-*"));
        Assert.Equal("not valid json {{{", File.ReadAllText(copy));
    }

    [Fact]
    public void Load_CopyCannotBeMade_BlocksSaving()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(filePath, "not valid json {{{");
        var history = new CommandHistory(filePath, clock: () => t0);
        // A directory squatting on the copy's name makes the copy fail.
        Directory.CreateDirectory(
            filePath
                + ".unreadable-"
                + t0.ToLocalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
        );

        var error = Assert.Throws<HistoryLoadException>(history.Load);
        history.Record("ls", null);
        history.Save();

        Assert.Equal("not valid json {{{", File.ReadAllText(filePath));
        Assert.Contains("will not save", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_DropsMalformedRows()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(
            filePath,
            """
            {"Entries":[
              {"Command":null,"Directory":null,"Count":1,"LastUsed":"2026-01-01T00:00:00Z"},
              {"Directory":null,"Count":1,"LastUsed":"2026-01-01T00:00:00Z"},
              {"Command":"   ","Directory":null,"Count":1,"LastUsed":"2026-01-01T00:00:00Z"},
              {"Command":"zero","Directory":null,"Count":0,"LastUsed":"2026-01-01T00:00:00Z"},
              {"Command":"two\nlines","Directory":null,"Count":1,"LastUsed":"2026-01-01T00:00:00Z"},
              {"Command":"git status","Directory":null,"Count":2,"LastUsed":"2026-01-01T00:00:00Z"}
            ],"ImportedPowerShellHistory":true}
            """
        );
        var history = new CommandHistory(filePath, clock: () => t0);

        history.Load();

        var entry = Assert.Single(history.Entries);
        Assert.Equal("git status", entry.Command);
        Assert.False(history.LoadFailed);
        Assert.Equal(["git status"], history.Suggest("git", null, 5));
    }

    [Fact]
    public void Load_OldStringArrayFile_DropsNullAndMultiLineCommands()
    {
        var filePath = Path.Combine(TempDir, "history.json");
        File.WriteAllText(filePath, "[\"a\",null,\"b\\r\\nc\",\"d\"]");

        var history = new CommandHistory(filePath, clock: () => t0);
        history.Load();

        Assert.Equal(["a", "d"], history.GetAll());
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
    public void Suggest_PrefersCurrentFolderThenFrecency()
    {
        var history = new CommandHistory(clock: () => t0);
        history.Record("git add .", @"C:\Other");
        history.Record("git add .", @"C:\Other");
        history.Record("git commit", @"C:\Code");

        Assert.Equal(["git commit", "git add ."], history.Suggest("git", @"c:\code\", 5));
    }

    [Fact]
    public void Suggest_BlankInputWithoutFolder_IsEmpty()
    {
        var history = new CommandHistory();
        history.Record("git add .", null);

        Assert.Empty(history.Suggest("", null, 5));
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

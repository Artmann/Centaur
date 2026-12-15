using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class PowerShellHistoryImportTests : TempDirectory
{
    [Fact]
    public void Parse_SkipsBlankLines()
    {
        var commands = PowerShellHistoryImport.Parse(["ls", "", "   ", "pwd"]);

        Assert.Equal(["ls", "pwd"], commands);
    }

    [Fact]
    public void Parse_JoinsBacktickContinuations()
    {
        var commands = PowerShellHistoryImport.Parse(["Get-Thing `", "  -Flag", "ls"]);

        Assert.Equal(["Get-Thing `\n  -Flag", "ls"], commands);
    }

    [Fact]
    public void Parse_KeepsDuplicates()
    {
        var commands = PowerShellHistoryImport.Parse(["ls", "pwd", "ls"]);

        Assert.Equal(["ls", "pwd", "ls"], commands);
    }

    [Fact]
    public void Import_CountsRepeats_AndOrdersByLastOccurrence()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var history = new CommandHistory(clock: () => now);

        history.Import(["ls", "pwd", "ls", "git status"]);

        var entries = history.Entries;
        Assert.Equal(3, entries.Count);
        var ls = entries.Single(e => e.Command == "ls");
        Assert.Equal(2, ls.Count);
        Assert.Null(ls.Directory);
        Assert.Equal(["pwd", "ls", "git status"], history.GetAll());
    }

    [Fact]
    public void Import_NeverMovesAnExistingEntryBackwards()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var history = new CommandHistory(clock: () => now);
        history.Record("ls", null);

        history.Import(["ls", "pwd"]);

        Assert.Equal(now, history.Entries.Single(e => e.Command == "ls").LastUsed);
    }

    [Fact]
    public void Import_PastCap_KeepsHighestScoring()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var history = new CommandHistory(clock: () => now);
        history.Record("kept", @"C:\Code");
        history.Record("kept", @"C:\Code");
        history.Record("ls", null);
        var commands = Enumerable.Range(0, 5000).Select(i => $"command-{i}").ToList();
        commands.Add("ls");

        history.Import(commands);

        var entries = history.Entries;
        Assert.Equal(5000, entries.Count);
        Assert.Contains(entries, e => e.Command == "kept" && e.Count == 2);
        Assert.Equal(2, entries.Single(e => e.Command == "ls").Count);
        Assert.Contains(entries, e => e.Command == "command-4999");
        // The oldest imported commands score lowest and are the ones dropped.
        Assert.DoesNotContain(entries, e => e.Command == "command-0");
        Assert.DoesNotContain(entries, e => e.Command == "command-1");
        Assert.Equal(5000, entries.Select(e => (e.Command, e.Directory)).Distinct().Count());
    }

    [Fact]
    public void Import_LargeHistory_IsLinear()
    {
        var history = new CommandHistory();
        var commands = Enumerable.Range(0, 50_000).Select(i => $"command-{i}").ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();

        history.Import(commands);

        Assert.Equal(5000, history.Entries.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Import_SkipsMultiLineCommands()
    {
        var history = new CommandHistory();

        history.Import(
            PowerShellHistoryImport.Parse(["Get-Thing `", "  -Flag", "ls", "echo a\r\nb"])
        );

        Assert.Equal(["ls"], history.GetAll());
    }

    [Fact]
    public void Import_SkipsTrailingBacktickAtEndOfFile()
    {
        var history = new CommandHistory();

        history.Import(PowerShellHistoryImport.Parse(["ls", "Get-Thing `"]));

        Assert.Equal(["ls"], history.GetAll());
    }

    [Fact]
    public async Task Activate_ImportsOnce_ThenSetsFlag()
    {
        var psPath = TempFile("ps.txt");
        File.WriteAllLines(psPath, ["ls", "pwd", "ls"]);
        var historyPath = TempFile("history.json");
        var notifications = new RecordingNotifications();

        var history = new CommandHistory(historyPath);
        var extension = new SuggestionExtension(history, notifications, psPath);
        await extension.ActivateAsync(new ExtensionHost());

        Assert.True(history.ImportedPowerShellHistory);
        Assert.Equal(2, history.Entries.Count);
        Assert.Empty(notifications.Shown);

        // Saving runs in the background; disposing is what guarantees it reached the disk.
        await extension.DisposeAsync();
        var reloaded = new CommandHistory(historyPath);
        reloaded.Load();
        Assert.True(reloaded.ImportedPowerShellHistory);
        await using var second = new SuggestionExtension(reloaded, notifications, psPath);
        await second.ActivateAsync(new ExtensionHost());
        Assert.Equal(2, reloaded.Entries.Single(e => e.Command == "ls").Count);
    }

    [Fact]
    public async Task Activate_MissingFile_SetsFlagWithoutToast()
    {
        var notifications = new RecordingNotifications();
        var history = new CommandHistory(TempFile("history.json"));
        await using var extension = new SuggestionExtension(
            history,
            notifications,
            TempFile("nope.txt")
        );

        await extension.ActivateAsync(new ExtensionHost());

        Assert.True(history.ImportedPowerShellHistory);
        Assert.Empty(notifications.Shown);
    }

    [Fact]
    public async Task Activate_UnreadableFile_ShowsImportToast_AndSetsFlag()
    {
        // A directory where the file should be cannot be opened as a file.
        var psPath = TempFile("ps.txt");
        Directory.CreateDirectory(psPath);
        var notifications = new RecordingNotifications();
        var history = new CommandHistory(TempFile("history.json"));
        await using var extension = new SuggestionExtension(history, notifications, psPath);

        await extension.ActivateAsync(new ExtensionHost());

        Assert.True(history.ImportedPowerShellHistory);
        var (title, message, severity) = Assert.Single(notifications.Shown);
        Assert.Equal("History Error", title);
        Assert.Equal(NotificationSeverity.Warning, severity);
        Assert.StartsWith(
            $"Could not import your PowerShell history from {psPath}: ",
            message,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ". Suggestions will build up from the commands you run in Centaur.",
            message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("..", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Activate_LoadFailed_SkipsImport_AndOriginalSurvives()
    {
        var psPath = TempFile("ps.txt");
        File.WriteAllLines(psPath, ["ls", "pwd"]);
        var historyPath = TempFile("history.json");
        File.WriteAllText(historyPath, "not valid json {{{");
        var notifications = new RecordingNotifications();
        var history = new CommandHistory(historyPath);
        await using var extension = new SuggestionExtension(history, notifications, psPath);

        await extension.ActivateAsync(new ExtensionHost());

        Assert.Empty(history.Entries);
        Assert.False(history.ImportedPowerShellHistory);
        Assert.Equal("not valid json {{{", File.ReadAllText(historyPath));
        var copy = Assert.Single(Directory.GetFiles(TempDir, "history.json.unreadable-*"));
        var (title, message, severity) = Assert.Single(notifications.Shown);
        Assert.Equal("History Error", title);
        Assert.Equal(NotificationSeverity.Warning, severity);
        Assert.StartsWith("Could not load command history: ", message, StringComparison.Ordinal);
        Assert.Contains(copy, message, StringComparison.Ordinal);
    }
}

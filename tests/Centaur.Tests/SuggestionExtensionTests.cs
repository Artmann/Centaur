using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class SuggestionExtensionTests : TempDirectory
{
    [Fact]
    public async Task SuggestionExtension_RecordsDirectory()
    {
        var history = new CommandHistory(TempFile("history.json"));
        await using var extension = new SuggestionExtension(
            history,
            new RecordingNotifications(),
            TempFile("none.txt")
        );
        var host = new ExtensionHost();
        await extension.ActivateAsync(host);

        host.Events.Publish(new CommandSubmittedEvent("  git status  ", @"C:\Code"));

        var entry = Assert.Single(history.Entries);
        Assert.Equal("git status", entry.Command);
        Assert.Equal(CommandHistory.NormalizeDirectory(@"C:\Code"), entry.Directory);
    }

    /// <summary>History is written off the UI thread, so the last command can still be in
    /// flight when the app closes. Disposing waits for it.</summary>
    [Fact]
    public async Task DisposeAsync_WritesTheLastCommandToDisk()
    {
        var path = TempFile("history.json");
        var extension = new SuggestionExtension(
            new CommandHistory(path),
            new RecordingNotifications(),
            TempFile("none.txt")
        );
        var host = new ExtensionHost();
        await extension.ActivateAsync(host);

        host.Events.Publish(new CommandSubmittedEvent("dotnet test", @"C:\Code"));
        await extension.DisposeAsync();

        var reloaded = new CommandHistory(path);
        reloaded.Load();
        Assert.Contains(reloaded.Entries, e => e.Command == "dotnet test");
    }
}

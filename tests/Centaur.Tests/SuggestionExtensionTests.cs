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
        var extension = new SuggestionExtension(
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
}

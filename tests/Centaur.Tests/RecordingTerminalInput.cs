using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;

namespace Centaur.Tests;

/// <summary>
/// A pane's <see cref="TerminalInput"/> over a shell that is never started, with everything it
/// would write to the pty recorded instead.
/// </summary>
static class RecordingTerminalInput
{
    public static TerminalInput Create(
        string settingsPath,
        InlineSuggestions suggestions,
        VtParser parser,
        List<byte[]> sent
    )
    {
        var settings = new Settings(settingsPath);
        var shell = new ShellChannel(
            new RecordingNotifications(),
            settings,
            @"C:\Code",
            _ => { },
            () => { }
        );
        return new TerminalInput(shell, suggestions, new TerminalEventBus(), parser)
        {
            Send = sent.Add,
        };
    }
}

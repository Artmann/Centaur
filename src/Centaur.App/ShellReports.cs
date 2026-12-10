using Avalonia.Threading;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;

namespace Centaur.App;

/// <summary>
/// Turns what an integrated shell reports about itself - its folder (OSC 7) and each command
/// it runs (OSC 633;E) - into the pane's folder and history records.
///
/// The reports arrive on the PTY thread, and both are handed to the UI thread through the
/// same <c>post</c>, one closure per report, in the order the shell emitted them. That order
/// is what makes <c>cd centaur</c> run from <c>C:\Code</c> record under <c>C:\Code</c>: the
/// script emits 633;E before the OSC 7 that moves the pane, the dispatcher runs same-priority
/// posts first-in first-out, and the command's closure reads the pane's folder when it runs -
/// before the directory closure behind it has moved anything.
/// </summary>
public sealed class ShellReports
{
    const string missingIntegrationMessage =
        "Shell integration didn't start in this pane, so suggestions here won't know which folder you're in. If your profile replaces the prompt after it loads, or the shell exits early, that can stop it.";

    static readonly TimeSpan missingIntegrationDelay = TimeSpan.FromSeconds(10);

    // Once per process, not per pane: a profile that breaks integration breaks it in every
    // pane, and one toast says all there is to say.
    static bool warnedMissingIntegration;

    readonly ShellChannel shell;
    readonly ITerminalEvents events;
    readonly INotificationService notifications;
    readonly Action<Action> post;

    int sawOutput;

    /// <param name="post">Runs an action on the UI thread, in posting order -
    /// <c>Dispatcher.UIThread.Post</c> in the app.</param>
    public ShellReports(
        ShellChannel shell,
        ITerminalEvents events,
        INotificationService notifications,
        Action<Action> post
    )
    {
        this.shell = shell;
        this.events = events;
        this.notifications = notifications;
        this.post = post;
    }

    public void Attach(OscHandler osc)
    {
        osc.WorkingDirectoryReported += OnWorkingDirectoryReported;
        osc.CommandReported += OnCommandReported;
    }

    /// <summary>OSC 7, on the PTY thread. Only a shell launched with the integration script
    /// speaks for the pane's folder: in a plain shell, an OSC 7 comes from a program running
    /// inside it - a WSL shell, ssh, an editor - and names a folder that is not the pane's.</summary>
    public void OnWorkingDirectoryReported(string path)
    {
        if (!shell.IsIntegrationRequested)
        {
            return;
        }

        post(() => shell.NoteReportedDirectory(path));
    }

    /// <summary>OSC 633;E, on the PTY thread. The folder is read inside the posted closure,
    /// which runs ahead of any directory report the shell sent after this command.</summary>
    public void OnCommandReported(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        var trimmed = command.Trim();
        post(() => events.Publish(new CommandSubmittedEvent(trimmed, shell.WorkingDirectory)));
    }

    /// <summary>Call for every chunk of output, on the PTY thread. The first chunk from a shell
    /// launched with integration starts the clock on its first folder report.</summary>
    public void NoteOutput()
    {
        if (Interlocked.Exchange(ref sawOutput, 1) == 1 || !shell.IsIntegrationRequested)
        {
            return;
        }

        post(StartMissingIntegrationTimer);
    }

    void StartMissingIntegrationTimer()
    {
        var timer = new DispatcherTimer { Interval = missingIntegrationDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            WarnIfIntegrationMissing();
        };
        timer.Start();
    }

    /// <summary>Shows the missing-integration toast when the shell was launched with
    /// integration but has not reported a folder, at most once per process. A pane the user
    /// has already closed has nothing to warn about. Returns whether it showed.</summary>
    internal bool WarnIfIntegrationMissing()
    {
        if (
            !shell.IsIntegrationRequested
            || !shell.IsConnected
            || shell.IsIntegrated
            || warnedMissingIntegration
        )
        {
            return false;
        }

        warnedMissingIntegration = true;
        notifications.Show(
            "Shell Integration",
            missingIntegrationMessage,
            NotificationSeverity.Warning
        );
        return true;
    }
}

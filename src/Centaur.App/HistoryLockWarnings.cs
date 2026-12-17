using Avalonia.Threading;
using Centaur.Core.Diagnostics;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Centaur.Pty.Windows;

namespace Centaur.App;

/// <summary>
/// Connects <see cref="HistoryLockAdvisor"/> to Windows and to the user: holders come from
/// <see cref="HistoryLockProbe"/>, and each one named becomes a warning toast. A pane hands it
/// its <see cref="InputLatency"/>, whose answers arrive on the pty read thread, so the look runs
/// on the thread pool and never holds up the shell's output.
/// </summary>
static class HistoryLockWarnings
{
    public static HistoryLockAdvisor Create(INotificationService notifications) =>
        new(
            () => [.. HistoryLockProbe.Holders().Select(held => held.Holder)],
            holder =>
                Dispatcher.UIThread.Post(() =>
                    notifications.Show(
                        "Shell history",
                        HistoryLockAdvisor.Message(holder),
                        NotificationSeverity.Warning
                    )
                )
        );

    public static void Watch(
        this HistoryLockAdvisor advisor,
        InputLatency latency,
        INotificationService notifications
    ) =>
        latency.Answered += (key, took) =>
        {
            if (took < HistoryLockAdvisor.SlowAnswer)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    advisor.Answered(key, took);
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() =>
                        notifications.Show(
                            "Shell history",
                            $"Up took {took.TotalSeconds:F1} s, and Centaur could not check "
                                + $"which PowerShell is holding the history lock: {ex.Message} "
                                + "Closing PowerShell windows you no longer use may help.",
                            NotificationSeverity.Warning
                        )
                    );
                }
            });
        };
}

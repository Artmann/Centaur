using Centaur.Core.Diagnostics;
using Centaur.Core.Hosting;

namespace Centaur.App;

/// <summary>
/// Keeps the app's performance metrics on disk, and only there: everything measured on
/// <see cref="CentaurMetrics"/> is summarised a minute at a time into the metrics folder
/// under <see cref="Centaur.Core.Terminal.ConfigPaths"/>, and days past
/// <see cref="Retention"/> are deleted at startup. <c>tools/metrics-report.ps1</c> reads the
/// folder back.
///
/// The recorder starts in the constructor rather than on activation, so what the other
/// extensions measure while activating - loading the history - is caught too.
/// </summary>
public sealed class MetricsExtension : IExtension
{
    public static readonly TimeSpan FlushInterval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    readonly INotificationService notifications;
    readonly MetricsLog log;
    readonly MetricsRecorder recorder;
    readonly Lock flushing = new();
    ITimer? timer;
    bool failing;

    public MetricsExtension(
        INotificationService notifications,
        MetricsLog log,
        string meterName = CentaurMetrics.MeterName
    )
    {
        this.notifications = notifications;
        this.log = log;
        recorder = new MetricsRecorder(meterName);
    }

    public Task ActivateAsync(IExtensionContext context)
    {
        try
        {
            log.Prune(DateTimeOffset.Now, Retention);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notifications.Show(
                "Metrics",
                $"Could not delete old metrics from {log.Directory}: {ex.Message.TrimEnd('.', ' ')}. "
                    + "They will be tried again next start; you can also delete the files by hand.",
                NotificationSeverity.Warning
            );
        }

        timer = TimeProvider.System.CreateTimer(_ => Flush(), null, FlushInterval, FlushInterval);
        return Task.CompletedTask;
    }

    /// <summary>Writes the interval measured so far. A failure is reported once, and again
    /// only after a write has worked in between, so a read-only folder is one toast rather
    /// than one a minute.</summary>
    public void Flush()
    {
        lock (flushing)
        {
            try
            {
                log.Append(DateTimeOffset.Now, recorder.Collect());
                failing = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!failing)
                {
                    notifications.Show(
                        "Metrics",
                        $"Could not write performance metrics to {log.Directory}: {ex.Message.TrimEnd('.', ' ')}. "
                            + "Centaur keeps working and tries again every minute; check the folder is writable.",
                        NotificationSeverity.Warning
                    );
                }
                failing = true;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (timer != null)
        {
            await timer.DisposeAsync();
        }
        Flush();
        recorder.Dispose();
    }
}

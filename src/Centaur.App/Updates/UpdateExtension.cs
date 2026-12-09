using System.Diagnostics;
using Centaur.Core.Hosting;

namespace Centaur.App;

/// <summary>
/// Keeps an installed Centaur up to date. Shortly after startup, and every few hours after
/// that, it asks GitHub for a newer release and downloads it in the background.
///
/// It never restarts the app to apply what it downloaded: a terminal restarting itself kills
/// every shell in it. <see cref="StartupUpdate"/> applies the downloaded update the next time
/// Centaur starts alone, and the toast says so.
/// </summary>
public sealed class UpdateExtension : IExtension
{
    public const string RepositoryUrl = "https://github.com/Artmann/Centaur";

    /// <summary>Where a user can get a release by hand when the updater cannot.</summary>
    public const string ReleasesUrl = RepositoryUrl + "/releases/latest";

    /// <summary>Long enough to stay out of the way of startup, which is busy restoring tabs and
    /// spawning shells.</summary>
    static readonly TimeSpan startupDelay = TimeSpan.FromSeconds(30);

    /// <summary>A terminal stays open for days; checking only at startup would leave it behind.</summary>
    static readonly TimeSpan checkInterval = TimeSpan.FromHours(6);

    readonly IAppUpdater updater;
    readonly INotificationService notifications;
    readonly CancellationTokenSource shutdown = new();

    /// <summary>The version already downloaded and announced, so a later check that finds the
    /// same release says nothing.</summary>
    string? downloaded;

    /// <summary>A failed check warns once per run, not every six hours.</summary>
    bool warnedAboutCheck;

    Task? loop;
    bool disposed;

    readonly StartupUpdateOutcome startup;

    public UpdateExtension(
        IAppUpdater updater,
        INotificationService notifications,
        StartupUpdateOutcome startup
    )
    {
        this.updater = updater;
        this.notifications = notifications;
        this.startup = startup;
    }

    public Task ActivateAsync(IExtensionContext context)
    {
        if (startup.Failure is { } failure)
        {
            notifications.Show(
                "Could not install the downloaded Centaur update",
                $"{failure.Message}. Centaur started on the version you already had and will try "
                    + $"again next time. If this keeps happening, install the latest version from "
                    + $"{ReleasesUrl}.",
                NotificationSeverity.Warning
            );
        }

        if (updater.IsInstalled)
        {
            loop = Task.Run(() => RunAsync(shutdown.Token));
        }

        return Task.CompletedTask;
    }

    async Task RunAsync(CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(startupDelay, cancellation).ConfigureAwait(false);

            while (!cancellation.IsCancellationRequested)
            {
                await CheckOnceAsync(cancellation).ConfigureAwait(false);
                await Task.Delay(checkInterval, cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down. Nothing was lost: the next start checks again.
        }
    }

    /// <summary>One check, and a download if it found something new. Never throws: every
    /// failure ends as a toast, or - for the ones that are not the user's problem - a trace.</summary>
    internal async Task CheckOnceAsync(CancellationToken cancellation)
    {
        var version = await FindNewVersionAsync(cancellation).ConfigureAwait(false);
        if (version is null || version == downloaded)
        {
            return;
        }

        if (await TryDownloadAsync(version, cancellation).ConfigureAwait(false))
        {
            downloaded = version;
            notifications.Show(
                $"Centaur {version} is ready",
                "It will be installed the next time you start Centaur with no other Centaur "
                    + "window open. Your tabs, history and settings carry over.",
                NotificationSeverity.Info
            );
        }
    }

    /// <summary>The newer release's version, or null when there is none or the check failed.</summary>
    async Task<string?> FindNewVersionAsync(CancellationToken cancellation)
    {
        try
        {
            return await updater.CheckAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (HttpRequestException ex)
        {
            // Offline, or GitHub is unreachable. Treated as "no update found" rather than
            // warned about, or a laptop without a connection would warn on every launch.
            Trace.WriteLine($"Update check could not reach GitHub: {ex.Message}");
            return null;
        }
        catch (Exception ex)
        {
            WarnAboutCheck(ex);
            return null;
        }
    }

    async Task<bool> TryDownloadAsync(string version, CancellationToken cancellation)
    {
        try
        {
            await updater.DownloadAsync(cancellation).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            notifications.Show(
                $"Could not download Centaur {version}",
                $"{ex.Message}. Centaur will try again in a few hours, or you can install it "
                    + $"yourself from {ReleasesUrl}.",
                NotificationSeverity.Warning
            );
            return false;
        }
    }

    void WarnAboutCheck(Exception ex)
    {
        if (warnedAboutCheck)
        {
            Trace.WriteLine($"Update check failed again: {ex.Message}");
            return;
        }

        warnedAboutCheck = true;
        notifications.Show(
            "Could not check for Centaur updates",
            $"{ex.Message}. Centaur will try again in a few hours. If this keeps happening, "
                + $"install the latest version from {ReleasesUrl}.",
            NotificationSeverity.Warning
        );
    }

    /// <summary>Idempotent: the container disposes this once as itself and once through its
    /// <see cref="IExtension"/> forward.</summary>
    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        await shutdown.CancelAsync().ConfigureAwait(false);

        if (loop is not null)
        {
            await loop.ConfigureAwait(false);
        }

        shutdown.Dispose();
    }
}

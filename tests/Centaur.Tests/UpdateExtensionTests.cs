using Centaur.App;
using Centaur.Core.Hosting;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The decisions the updater makes around Velopack: whether to look at all, when to download,
/// and what the user is told. Velopack itself sits behind <see cref="IAppUpdater"/>, so none of
/// this touches the network or needs an installed copy of the app.
/// </summary>
public class UpdateExtensionTests
{
    [Fact]
    public async Task A_copy_that_was_not_installed_never_checks()
    {
        // `dotnet run`, the test host and the verification harness all run from a build folder.
        // Velopack cannot update those, and asking GitHub on their behalf is wasted traffic.
        var updater = new FakeUpdater { IsInstalled = false };
        var (extension, _) = Create(updater);

        await extension.ActivateAsync(new ExtensionHost());
        await extension.DisposeAsync();

        Assert.Equal(0, updater.Checks);
    }

    [Fact]
    public async Task An_available_update_is_downloaded_and_announced()
    {
        var updater = new FakeUpdater { Available = "1.2.0" };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(1, updater.Downloads);
        var (title, message, severity) = Assert.Single(notifications.Shown);
        Assert.Equal(NotificationSeverity.Info, severity);
        Assert.Contains("1.2.0", title, StringComparison.Ordinal);
        Assert.Contains("next time you start Centaur", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_update_already_downloaded_is_not_downloaded_or_announced_again()
    {
        // The check runs every few hours in a terminal that may stay open for days. Once the
        // update is waiting on disk, saying so again every time is noise.
        var updater = new FakeUpdater { Available = "1.2.0" };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);
        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(1, updater.Downloads);
        Assert.Single(notifications.Shown);
    }

    [Fact]
    public async Task A_newer_release_after_the_first_is_downloaded_and_announced_too()
    {
        var updater = new FakeUpdater { Available = "1.2.0" };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);
        updater.Available = "1.3.0";
        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(2, updater.Downloads);
        Assert.Contains("1.3.0", notifications.Shown[^1].Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Being_up_to_date_says_nothing()
    {
        var updater = new FakeUpdater { Available = null };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(1, updater.Checks);
        Assert.Equal(0, updater.Downloads);
        Assert.Empty(notifications.Shown);
    }

    [Fact]
    public async Task Being_offline_says_nothing()
    {
        // A laptop on a train would otherwise get a warning on every launch. Not reaching
        // GitHub is treated as "no update found", and the next check tries again.
        var updater = new FakeUpdater { CheckFailure = new HttpRequestException("No such host") };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Empty(notifications.Shown);
    }

    [Fact]
    public async Task A_check_that_fails_for_another_reason_warns()
    {
        var updater = new FakeUpdater
        {
            CheckFailure = new InvalidOperationException("The release feed is malformed"),
        };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);

        AssertSingleWarning(
            notifications,
            "Could not check for Centaur updates",
            "The release feed is malformed"
        );
    }

    [Fact]
    public async Task A_failed_check_warns_once_rather_than_every_few_hours()
    {
        var updater = new FakeUpdater
        {
            CheckFailure = new InvalidOperationException("The release feed is malformed"),
        };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);
        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Single(notifications.Shown);
    }

    [Fact]
    public async Task A_failed_download_warns_and_is_retried_on_the_next_check()
    {
        // Found an update and then lost it half way: the user was never told one existed, so
        // this is the failure worth hearing about - with a way to get it by hand.
        var updater = new FakeUpdater
        {
            Available = "1.2.0",
            DownloadFailure = new IOException("The disk is full"),
        };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);

        AssertSingleWarning(notifications, "Could not download Centaur 1.2.0", "The disk is full");

        updater.DownloadFailure = null;
        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(2, updater.Downloads);
        Assert.Equal(NotificationSeverity.Info, notifications.Shown[^1].Severity);
    }

    [Fact]
    public async Task Shutting_down_mid_check_is_not_reported_as_a_failure()
    {
        var updater = new FakeUpdater { CheckFailure = new OperationCanceledException() };
        var (extension, notifications) = Create(updater);

        await extension.CheckOnceAsync(CancellationToken.None);

        Assert.Empty(notifications.Shown);
    }

    [Fact]
    public async Task An_update_that_failed_to_install_at_startup_is_reported_once_the_window_is_up()
    {
        // The install runs in Main, before there is a window to toast in, so the failure is
        // carried here and shown on activation.
        var notifications = new RecordingNotifications();
        var extension = new UpdateExtension(
            new FakeUpdater { IsInstalled = false },
            notifications,
            new StartupUpdateOutcome(new IOException("Access is denied"))
        );

        await extension.ActivateAsync(new ExtensionHost());
        await extension.DisposeAsync();

        AssertSingleWarning(
            notifications,
            "Could not install the downloaded Centaur update",
            "Access is denied"
        );
    }

    [Fact]
    public async Task Disposing_twice_is_harmless()
    {
        // The container disposes it once as itself and once through its IExtension forward.
        var (extension, _) = Create(new FakeUpdater());
        await extension.ActivateAsync(new ExtensionHost());

        await extension.DisposeAsync();
        await extension.DisposeAsync();
    }

    static void AssertSingleWarning(
        RecordingNotifications notifications,
        string title,
        string cause
    )
    {
        // Every warning names what went wrong and where to get a release by hand.
        var shown = Assert.Single(notifications.Shown);
        Assert.Equal(NotificationSeverity.Warning, shown.Severity);
        Assert.Equal(title, shown.Title);
        Assert.Contains(cause, shown.Message, StringComparison.Ordinal);
        Assert.Contains(UpdateExtension.ReleasesUrl, shown.Message, StringComparison.Ordinal);
    }

    static (UpdateExtension, RecordingNotifications) Create(FakeUpdater updater)
    {
        var notifications = new RecordingNotifications();
        return (
            new UpdateExtension(updater, notifications, StartupUpdateOutcome.None),
            notifications
        );
    }

    sealed class FakeUpdater : IAppUpdater
    {
        public bool IsInstalled { get; set; } = true;
        public string? Available { get; set; }
        public Exception? CheckFailure { get; set; }
        public Exception? DownloadFailure { get; set; }
        public int Checks { get; private set; }
        public int Downloads { get; private set; }

        public Task<string?> CheckAsync(CancellationToken cancellation)
        {
            Checks++;
            return CheckFailure is null
                ? Task.FromResult(Available)
                : Task.FromException<string?>(CheckFailure);
        }

        public Task DownloadAsync(CancellationToken cancellation)
        {
            Downloads++;
            return DownloadFailure is null
                ? Task.CompletedTask
                : Task.FromException(DownloadFailure);
        }
    }

    sealed class RecordingNotifications : INotificationService
    {
        public List<(string Title, string Message, NotificationSeverity Severity)> Shown { get; } =
        [];

        public void Show(
            string title,
            string message,
            NotificationSeverity severity = NotificationSeverity.Info
        ) => Shown.Add((title, message, severity));
    }
}

using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Centaur.App;

/// <summary>
/// <see cref="IAppUpdater"/> over Velopack, reading releases straight from the repository's
/// GitHub Releases. The release workflow packs and uploads each version there, so there is no
/// update server to run.
/// </summary>
public sealed class VelopackUpdater : IAppUpdater
{
    /// <summary>
    /// Built on first use, not with the container. <see cref="UpdateManager"/> throws when it is
    /// created before <c>VelopackApp.Build().Run()</c> has set up its locator, which is the case
    /// in every process that does not start through <c>Program.Main</c> - the tests
    /// resolving the service graph among them.
    /// </summary>
    readonly Lazy<UpdateManager> manager = new(() =>
        new UpdateManager(
            new GithubSource(UpdateExtension.RepositoryUrl, accessToken: null, prerelease: false)
        )
    );

    UpdateInfo? found;

    public bool IsInstalled => VelopackLocator.IsCurrentSet && manager.Value.IsInstalled;

    public async Task<string?> CheckAsync(CancellationToken cancellation)
    {
        // Velopack's check takes no token; checking before and after is what keeps a check
        // that outlives the app from reporting into a window that is gone.
        cancellation.ThrowIfCancellationRequested();
        found = await manager.Value.CheckForUpdatesAsync().ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        return found?.TargetFullRelease.Version.ToString();
    }

    public async Task DownloadAsync(CancellationToken cancellation)
    {
        if (found is null)
        {
            throw new InvalidOperationException("There is no update to download; check first.");
        }

        await manager
            .Value.DownloadUpdatesAsync(found, cancelToken: cancellation)
            .ConfigureAwait(false);
    }
}

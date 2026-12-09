namespace Centaur.App;

/// <summary>
/// The two things the app asks of its updater. Velopack is behind it so that the decisions made
/// around it - when to look, what to tell the user, which failures are worth a toast - can be
/// tested without a network or an installed copy of the app.
/// </summary>
public interface IAppUpdater
{
    /// <summary>False when running from a build folder (`dotnet run`, the tests, the
    /// verification harness), which Velopack cannot update.</summary>
    bool IsInstalled { get; }

    /// <summary>The newest version newer than this one, or null when this is the newest.</summary>
    Task<string?> CheckAsync(CancellationToken cancellation);

    /// <summary>Downloads the update the last <see cref="CheckAsync"/> found, ready to be
    /// applied the next time the app starts.</summary>
    Task DownloadAsync(CancellationToken cancellation);
}

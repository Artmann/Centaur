using System.ComponentModel;
using System.Diagnostics;
using Velopack;
using Velopack.Sources;

namespace Centaur.App;

/// <summary>What happened to a downloaded update at startup, carried from <c>Program.Main</c>
/// - which runs before there is a window to report in - to <see cref="UpdateExtension"/>.</summary>
public sealed record StartupUpdateOutcome(Exception? Failure)
{
    public static readonly StartupUpdateOutcome None = new(Failure: null);
}

/// <summary>
/// Installs an update that was downloaded in an earlier session, before the app starts.
///
/// Velopack's own apply-on-startup is turned off in <c>Program.Main</c>, because applying
/// an update terminates every process running from the install folder: with two Centaur
/// windows open, starting a third would kill the other two and every shell in them. This applies
/// the update only when nothing else would die, and otherwise leaves it for a later start.
/// </summary>
public static class StartupUpdate
{
    /// <summary>How the last <see cref="ApplyIfSafe"/> went, kept until there is a window to
    /// say so in.</summary>
    public static StartupUpdateOutcome Outcome { get; private set; } = StartupUpdateOutcome.None;

    /// <summary>Applies a pending update and restarts into it, when that is safe. Returns
    /// normally when there was nothing to do or it was not safe; does not return at all when it
    /// applied one, because the process exits for the updater.</summary>
    public static void ApplyIfSafe(string[] args)
    {
        Outcome = TryApply(args);
    }

    static StartupUpdateOutcome TryApply(string[] args)
    {
        try
        {
            var manager = new UpdateManager(
                new GithubSource(
                    UpdateExtension.RepositoryUrl,
                    accessToken: null,
                    prerelease: false
                )
            );

            var ownPath = Environment.ProcessPath;
            if (!manager.IsInstalled || ownPath is null)
            {
                return StartupUpdateOutcome.None;
            }

            var pending = manager.UpdatePendingRestart;
            if (
                pending is null
                || !ShouldApply(true, Environment.ProcessId, ownPath, RunningInstances(ownPath))
            )
            {
                return StartupUpdateOutcome.None;
            }

            manager.ApplyUpdatesAndRestart(pending, args);
            return StartupUpdateOutcome.None;
        }
        catch (Exception ex)
        {
            return new StartupUpdateOutcome(ex);
        }
    }

    /// <summary>
    /// Whether applying is safe: an update is waiting, and no other process is running from the
    /// same executable. A process whose path cannot be read counts against it - not knowing
    /// where it runs from is not knowing it is safe to kill.
    /// </summary>
    internal static bool ShouldApply(
        bool updatePending,
        int ownId,
        string ownPath,
        IEnumerable<(int Id, string? Path)> running
    )
    {
        if (!updatePending)
        {
            return false;
        }

        return !running.Any(process =>
            process.Id != ownId
            && (
                process.Path is null
                || string.Equals(process.Path, ownPath, StringComparison.OrdinalIgnoreCase)
            )
        );
    }

    /// <summary>Every process with this executable's name, with where it runs from.</summary>
    static List<(int Id, string? Path)> RunningInstances(string ownPath)
    {
        var found = new List<(int Id, string? Path)>();

        foreach (
            var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ownPath))
        )
        {
            using (process)
            {
                string? path;
                try
                {
                    path = process.MainModule?.FileName;
                }
                catch (InvalidOperationException)
                {
                    // Exited between being listed and being asked: it is not running.
                    continue;
                }
                catch (Win32Exception)
                {
                    path = null;
                }

                found.Add((process.Id, path));
            }
        }

        return found;
    }
}

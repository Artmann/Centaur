using System.Globalization;

namespace Centaur.Core.Terminal;

/// <summary>A process holding PowerShell's history lock. <paramref name="IsOwnShell"/> is true
/// for a shell this Centaur started, which releases the lock itself at its next prompt.</summary>
public readonly record struct HistoryLockHolder(
    int ProcessId,
    string ProcessName,
    DateTime? Started,
    bool IsOwnShell
);

/// <summary>
/// Names the shell outside Centaur that keeps PowerShell's history lock. Every PowerShell on the
/// machine shares that one lock, Up and Down wait a full second for it, and PSReadLine 2.0 -
/// Windows PowerShell's - can keep it for good. Centaur cannot release a lock another process
/// holds, but the user can close that process, so each holder is named once.
///
/// Only a slow Up or Down triggers a look, so the probe costs nothing while history is quick.
/// </summary>
public sealed class HistoryLockAdvisor(
    Func<IReadOnlyList<HistoryLockHolder>> findHolders,
    Action<HistoryLockHolder> warn
)
{
    /// <summary>PSReadLine gives up on the lock after a second. An answer this slow is that
    /// wait, not a busy shell.</summary>
    public static readonly TimeSpan SlowAnswer = TimeSpan.FromMilliseconds(900);

    readonly Lock gate = new();
    readonly HashSet<int> named = [];

    public void Answered(string key, TimeSpan took)
    {
        if (took < SlowAnswer || key is not ("up" or "down"))
        {
            return;
        }

        foreach (var holder in findHolders())
        {
            if (!holder.IsOwnShell && FirstTime(holder.ProcessId))
            {
                warn(holder);
            }
        }
    }

    bool FirstTime(int processId)
    {
        lock (gate)
        {
            return named.Add(processId);
        }
    }

    public static string Message(HistoryLockHolder holder)
    {
        var started = holder.Started is { } at
            ? ", started " + at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture)
            : "";
        return $"Up is waiting a second on PowerShell's history lock, which {holder.ProcessName} "
            + $"(PID {holder.ProcessId}{started}) is holding outside Centaur. "
            + "Close that shell to make Up instant again.";
    }
}

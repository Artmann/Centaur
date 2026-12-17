using Centaur.Pty.Windows;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// Finds who holds a PowerShell history lock by asking Windows, against a real named mutex
/// with PSReadLine's prefix. PSReadLine 2.0 and 2.4 hash the history path differently, so the
/// probe goes by the prefix and never has to recompute either hash.
/// </summary>
public class HistoryLockProbeTests
{
    static string NewLockName() =>
        "PSReadLineHistoryFile_centaurtest" + Guid.NewGuid().ToString("N");

    [Fact]
    public void Holders_NamesTheProcessThatHoldsTheLock()
    {
        var name = NewLockName();
        using var mutex = new Mutex(initiallyOwned: true, name);

        var holder = Assert.Single(HistoryLockProbe.Holders(), h => h.LockName == name);

        Assert.Equal(Environment.ProcessId, holder.Holder.ProcessId);
        Assert.False(string.IsNullOrEmpty(holder.Holder.ProcessName));
        Assert.NotNull(holder.Holder.Started);
        mutex.ReleaseMutex();
    }

    [Fact]
    public void Holders_LeavesOutALockNobodyHolds()
    {
        var name = NewLockName();
        using var mutex = new Mutex(initiallyOwned: false, name);

        Assert.DoesNotContain(HistoryLockProbe.Holders(), h => h.LockName == name);
    }

    /// <summary>Centaur's shells are its direct children; the test host is nobody's shell.</summary>
    [Fact]
    public void Holders_TellsAShellOfOursFromAStranger()
    {
        var name = NewLockName();
        using var mutex = new Mutex(initiallyOwned: true, name);

        var holder = Assert.Single(HistoryLockProbe.Holders(), h => h.LockName == name);

        Assert.False(holder.Holder.IsOwnShell);
        mutex.ReleaseMutex();
    }
}

using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// PowerShell's history lock is one mutex shared by every PowerShell on the machine, and Up
/// waits a full second for it. When a shell outside Centaur keeps it, nothing in Centaur can
/// release it, but the user can close that shell - so the advisor names it.
/// </summary>
public class HistoryLockAdvisorTests
{
    static readonly HistoryLockHolder Stray = new(
        62740,
        "powershell.exe",
        new DateTime(2026, 12, 16, 23, 12, 0),
        IsOwnShell: false
    );

    readonly List<HistoryLockHolder> holders = [];
    readonly List<HistoryLockHolder> warned = [];
    int probes;

    HistoryLockAdvisor NewAdvisor() =>
        new(
            () =>
            {
                probes++;
                return holders;
            },
            warned.Add
        );

    [Fact]
    public void ASlowUp_NamesTheShellHoldingTheLock()
    {
        holders.Add(Stray);

        NewAdvisor().Answered("up", TimeSpan.FromMilliseconds(1004));

        Assert.Equal(Stray, Assert.Single(warned));
    }

    [Fact]
    public void ASlowDown_IsTheSameWait()
    {
        holders.Add(Stray);

        NewAdvisor().Answered("down", TimeSpan.FromMilliseconds(1004));

        Assert.Single(warned);
    }

    [Fact]
    public void AQuickUp_DoesNotLookForAHolder()
    {
        holders.Add(Stray);

        NewAdvisor().Answered("up", TimeSpan.FromMilliseconds(20));

        Assert.Equal(0, probes);
        Assert.Empty(warned);
    }

    [Fact]
    public void OtherSlowKeys_DoNotLookForAHolder()
    {
        holders.Add(Stray);

        NewAdvisor().Answered("enter", TimeSpan.FromSeconds(3));

        Assert.Equal(0, probes);
    }

    /// <summary>Centaur's own shells release the lock at their next prompt, so blaming one
    /// would send the user to close a pane for nothing.</summary>
    [Fact]
    public void AShellOfOurOwn_IsNotNamed()
    {
        holders.Add(Stray with { IsOwnShell = true });

        NewAdvisor().Answered("up", TimeSpan.FromMilliseconds(1004));

        Assert.Empty(warned);
    }

    [Fact]
    public void TheSameHolder_IsNamedOnce()
    {
        holders.Add(Stray);
        var advisor = NewAdvisor();

        advisor.Answered("up", TimeSpan.FromMilliseconds(1004));
        advisor.Answered("up", TimeSpan.FromMilliseconds(1004));

        Assert.Single(warned);
    }

    [Fact]
    public void ANewHolder_IsNamedAfterAnEarlierOne()
    {
        holders.Add(Stray);
        var advisor = NewAdvisor();
        advisor.Answered("up", TimeSpan.FromMilliseconds(1004));

        holders[0] = Stray with { ProcessId = 1234 };
        advisor.Answered("up", TimeSpan.FromMilliseconds(1004));

        Assert.Equal(2, warned.Count);
    }

    [Fact]
    public void Message_NamesTheProcessAndWhatToDo()
    {
        Assert.Equal(
            "Up is waiting a second on PowerShell's history lock, which powershell.exe "
                + "(PID 62740, started 16 Dec 23:12) is holding outside Centaur. "
                + "Close that shell to make Up instant again.",
            HistoryLockAdvisor.Message(Stray)
        );
    }

    [Fact]
    public void Message_LeavesOutAStartTimeItCouldNotRead()
    {
        Assert.Equal(
            "Up is waiting a second on PowerShell's history lock, which powershell.exe "
                + "(PID 62740) is holding outside Centaur. "
                + "Close that shell to make Up instant again.",
            HistoryLockAdvisor.Message(Stray with { Started = null })
        );
    }
}

using Centaur.App;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The rules for when the layout on screen may be written over the saved one. Every test
/// drives the clock and the timer by hand, so "the shells died a second before the window
/// closed" is a sequence of calls rather than a race.
/// </summary>
public class SessionAutosaveTests
{
    DateTime now = new(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);
    readonly List<SessionData> written = [];
    readonly List<TimeSpan> ticksRequested = [];
    int paneCount = 3;

    SessionAutosave Create() =>
        new(
            capture: () =>
                new SessionData
                {
                    Tabs = Enumerable
                        .Range(0, paneCount)
                        .Select(i => new SessionTab { Title = $"t{i}" })
                        .ToList(),
                },
            write: written.Add,
            clock: () => now,
            scheduleTick: ticksRequested.Add
        );

    void Advance(TimeSpan by) => now += by;

    [Fact]
    public void Change_IsWrittenWhenTheDebounceTimerFires()
    {
        var autosave = Create();

        autosave.Changed();

        Assert.Equal([SessionAutosave.Debounce], ticksRequested);
        Assert.Empty(written);

        Advance(SessionAutosave.Debounce);
        autosave.Tick();

        Assert.Single(written);
        Assert.Equal(3, written[0].Tabs.Count);
    }

    [Fact]
    public void Tick_WithNothingChanged_WritesNothing()
    {
        var autosave = Create();

        autosave.Tick();

        Assert.Empty(written);
    }

    [Fact]
    public void LayoutLostToAShellExit_IsHeldBackForTheGracePeriod()
    {
        var autosave = Create();

        paneCount = 2;
        autosave.ShellExited();
        autosave.Changed();
        Advance(SessionAutosave.Debounce);
        autosave.Tick();

        Assert.Empty(written);
        Assert.Equal(SessionAutosave.ShellExitGrace - SessionAutosave.Debounce, ticksRequested[^1]);
    }

    [Fact]
    public void LayoutLostToAShellExit_IsWrittenOnceTheAppOutlivesTheGracePeriod()
    {
        var autosave = Create();

        paneCount = 2;
        autosave.ShellExited();
        autosave.Changed();
        Advance(SessionAutosave.Debounce);
        autosave.Tick();
        Advance(SessionAutosave.ShellExitGrace);
        autosave.Tick();

        Assert.Single(written);
        Assert.Equal(2, written[0].Tabs.Count);
    }

    [Fact]
    public void WindowClosed_WritesThePendingChange()
    {
        var autosave = Create();

        autosave.Changed();
        autosave.WindowClosed();

        Assert.Single(written);
    }

    [Fact]
    public void WindowClosed_WithNothingPending_WritesNothing()
    {
        var autosave = Create();

        autosave.WindowClosed();

        Assert.Empty(written);
    }

    /// <summary>
    /// The reboot that lost everything: Windows kills the shells, each exit closes its pane,
    /// the last one closes the window. None of that may reach the file.
    /// </summary>
    [Fact]
    public void ShellsDyingOneByOneUntilTheWindowCloses_LeaveTheSavedLayoutAlone()
    {
        var autosave = Create();

        for (var remaining = 2; remaining >= 0; remaining--)
        {
            paneCount = remaining;
            autosave.ShellExited();
            autosave.Changed();
            Advance(TimeSpan.FromMilliseconds(500));
            autosave.Tick();
        }
        autosave.WindowClosed();

        Assert.Empty(written);
    }

    [Fact]
    public void AfterTheWindowCloses_TeardownIsNeverWritten()
    {
        var autosave = Create();

        autosave.WindowClosed();
        paneCount = 0;
        autosave.Changed();
        Advance(SessionAutosave.ShellExitGrace);
        autosave.Tick();
        autosave.WindowClosed();

        Assert.Empty(written);
    }

    [Fact]
    public void SessionEnding_WritesThePendingChangeAtOnce()
    {
        var autosave = Create();

        autosave.Changed();
        autosave.SessionEnding();

        Assert.Single(written);
        Assert.Equal(3, written[0].Tabs.Count);
    }

    [Fact]
    public void SessionEnding_FreezesTheFileAgainstEverythingThatFollows()
    {
        var autosave = Create();

        autosave.SessionEnding();
        paneCount = 0;
        autosave.ShellExited();
        autosave.Changed();
        Advance(SessionAutosave.ShellExitGrace * 2);
        autosave.Tick();
        autosave.WindowClosed();

        Assert.Empty(written);
    }

    [Fact]
    public void SessionEnding_RightAfterAShellExit_KeepsTheLayoutFromBeforeIt()
    {
        var autosave = Create();

        paneCount = 2;
        autosave.ShellExited();
        autosave.Changed();
        autosave.SessionEnding();

        Assert.Empty(written);
    }

    [Fact]
    public void SessionEndCancelled_ResumesSavingWhatChangedMeanwhile()
    {
        var autosave = Create();

        autosave.SessionEnding();
        autosave.Changed();
        autosave.SessionEndCancelled();
        Advance(SessionAutosave.Debounce);
        autosave.Tick();

        Assert.Single(written);
    }
}

using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

public class ListWindowTests
{
    [Fact]
    public void Reveal_IndexAlreadyShown_LeavesTheWindowAlone()
    {
        Assert.Equal(10, ListWindow.Reveal(first: 10, index: 14, total: 100, capacity: 5));
    }

    [Fact]
    public void Reveal_IndexAboveTheWindow_PutsItOnTheFirstRow()
    {
        Assert.Equal(7, ListWindow.Reveal(first: 10, index: 7, total: 100, capacity: 5));
    }

    [Fact]
    public void Reveal_IndexBelowTheWindow_PutsItOnTheLastRow()
    {
        Assert.Equal(16, ListWindow.Reveal(first: 10, index: 20, total: 100, capacity: 5));
    }

    [Fact]
    public void Reveal_NeverLeavesEmptyRowsAfterTheEnd()
    {
        Assert.Equal(
            95,
            ListWindow.Reveal(first: int.MaxValue, index: 99, total: 100, capacity: 5)
        );
    }

    [Fact]
    public void Reveal_FewerItemsThanRows_StartsAtTheTop()
    {
        Assert.Equal(0, ListWindow.Reveal(first: 3, index: 2, total: 3, capacity: 5));
    }

    [Fact]
    public void Reveal_NoSelection_OnlyClamps()
    {
        Assert.Equal(0, ListWindow.Reveal(first: 4, index: -1, total: 0, capacity: 5));
    }

    [Fact]
    public void Scroll_MovesTheWindowAndStopsAtBothEnds()
    {
        Assert.Equal(7, ListWindow.Scroll(first: 10, delta: -3, total: 100, capacity: 5));
        Assert.Equal(0, ListWindow.Scroll(first: 1, delta: -3, total: 100, capacity: 5));
        Assert.Equal(95, ListWindow.Scroll(first: 94, delta: 3, total: 100, capacity: 5));
    }
}

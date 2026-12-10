using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>The picker list's own bookkeeping: what is listed, which row is chosen, and where
/// it is anchored.</summary>
public class SuggestionListStateTests
{
    [Fact]
    public void Open_SelectsFirst_WhichIsTheGhost()
    {
        var list = new SuggestionListState();

        list.Open(["git status", "git push", "git pull"], 12, 3);

        var snapshot = list.Read();
        Assert.True(snapshot.IsOpen);
        Assert.Equal(["git status", "git push", "git pull"], snapshot.Items);
        Assert.Equal(0, snapshot.Selected);
        Assert.Equal("git status", snapshot.SelectedItem);
        Assert.Equal((12, 3), (snapshot.AnchorColumn, snapshot.AnchorRow));
    }

    [Fact]
    public void Move_ClampsAtEnds()
    {
        var list = new SuggestionListState();
        list.Open(["a1", "a2", "a3"], 0, 0);

        list.Move(-1);
        Assert.Equal(0, list.Selected);

        list.Move(1);
        list.Move(1);
        list.Move(1);
        Assert.Equal(2, list.Selected);

        list.Move(-1);
        Assert.Equal(1, list.Selected);
    }

    [Fact]
    public void Refill_KeepsSelectionWhenPresent_ElseFirst_ClosesWhenEmpty()
    {
        var list = new SuggestionListState();
        list.Open(["git status", "git push", "git pull"], 4, 0);
        list.Move(2);

        list.Refill(["git push", "git pull"]);
        Assert.Equal("git pull", list.Read().SelectedItem);

        list.Refill(["git push"]);
        Assert.Equal(0, list.Selected);
        Assert.Equal("git push", list.Read().SelectedItem);

        list.Refill([]);
        Assert.False(list.IsOpen);
        Assert.Empty(list.Items);
    }

    [Fact]
    public void Close_ForgetsItems()
    {
        var list = new SuggestionListState();
        list.Open(["a1"], 0, 0);

        list.Close();

        Assert.False(list.IsOpen);
        Assert.Null(list.Read().SelectedItem);
    }
}

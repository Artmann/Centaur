using Centaur.Rendering;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// Where the picker list's rows go: never over the prompt line, never past the pane's edge,
/// and always showing the highlighted row.
/// </summary>
public class SuggestionListPlacementTests
{
    [Fact]
    public void Room_Below_PlacesUnderThePrompt()
    {
        var rows = SuggestionListOverlay.PlaceRows(
            anchorRow: 2,
            screenRows: 24,
            itemCount: 8,
            selected: 0,
            firstItem: 0
        );

        Assert.Equal(new ListRows(FirstRow: 3, Count: 8, FirstItem: 0), rows);
    }

    [Fact]
    public void PromptOnBottomRow_PlacesAbove()
    {
        var rows = SuggestionListOverlay.PlaceRows(
            anchorRow: 23,
            screenRows: 24,
            itemCount: 8,
            selected: 0,
            firstItem: 0
        );

        Assert.Equal(new ListRows(FirstRow: 15, Count: 8, FirstItem: 0), rows);
    }

    [Fact]
    public void ShortPane_MidPrompt_UsesTheLargerSide_AndNeverCoversThePrompt()
    {
        // 11 rows, prompt on row 5: 5 rows below, 5 above. Neither holds 8.
        var rows = SuggestionListOverlay.PlaceRows(
            anchorRow: 5,
            screenRows: 11,
            itemCount: 8,
            selected: 0,
            firstItem: 0
        );

        Assert.NotNull(rows);
        Assert.Equal(5, rows.Value.Count);
        Assert.True(rows.Value.FirstRow > 5 || rows.Value.FirstRow + rows.Value.Count <= 5);
        Assert.True(rows.Value.FirstRow >= 0 && rows.Value.FirstRow + rows.Value.Count <= 11);
    }

    [Fact]
    public void ShortPane_PromptNearTop_UsesBelow()
    {
        var rows = SuggestionListOverlay.PlaceRows(
            anchorRow: 1,
            screenRows: 6,
            itemCount: 8,
            selected: 0,
            firstItem: 0
        );

        Assert.Equal(new ListRows(FirstRow: 2, Count: 4, FirstItem: 0), rows);
    }

    [Fact]
    public void ShortPane_PromptOnBottomRow_StaysInsideThePane()
    {
        var rows = SuggestionListOverlay.PlaceRows(
            anchorRow: 5,
            screenRows: 6,
            itemCount: 8,
            selected: 0,
            firstItem: 0
        );

        Assert.Equal(new ListRows(FirstRow: 0, Count: 5, FirstItem: 0), rows);
    }

    [Fact]
    public void TwoRowPane_ShowsOneRow()
    {
        var rows = SuggestionListOverlay.PlaceRows(
            anchorRow: 1,
            screenRows: 2,
            itemCount: 8,
            selected: 0,
            firstItem: 0
        );

        Assert.Equal(new ListRows(FirstRow: 0, Count: 1, FirstItem: 0), rows);
    }

    [Fact]
    public void OneRowPane_HasNoRoom()
    {
        Assert.Null(
            SuggestionListOverlay.PlaceRows(
                anchorRow: 0,
                screenRows: 1,
                itemCount: 8,
                selected: 0,
                firstItem: 0
            )
        );
    }

    [Fact]
    public void Window_ScrollsToFollowTheSelection()
    {
        // Prompt on the bottom row of a 6-row pane: 5 visible rows over 8 items.
        var down = SuggestionListOverlay.PlaceRows(
            anchorRow: 5,
            screenRows: 6,
            itemCount: 8,
            selected: 6,
            firstItem: 0
        );
        Assert.Equal(2, down!.Value.FirstItem); // 5 rows: items 2..6

        // Moving back up inside the window leaves it where it is.
        var inside = SuggestionListOverlay.PlaceRows(
            anchorRow: 5,
            screenRows: 6,
            itemCount: 8,
            selected: 4,
            firstItem: 2
        );
        Assert.Equal(2, inside!.Value.FirstItem);

        var up = SuggestionListOverlay.PlaceRows(
            anchorRow: 5,
            screenRows: 6,
            itemCount: 8,
            selected: 0,
            firstItem: 2
        );
        Assert.Equal(0, up!.Value.FirstItem);
    }
}

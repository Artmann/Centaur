using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using SkiaSharp;

namespace Centaur.Rendering;

/// <summary>The pane rows the list occupies, and which item sits on the first of them.</summary>
public readonly record struct ListRows(int FirstRow, int Count, int FirstItem);

/// <summary>
/// The picker list of alternative commands, drawn under the prompt line - or above it when
/// there is no room below - with its commands lined up under the typed text.
///
/// Painted the way reverse search paints its rows: the terminal background behind them, the
/// highlighted row filled with the selection colour and marked by an accent bar in palette
/// blue, its text in the foreground and the rest in the overlays' dimmed text colour. Commands
/// only - no counts or labels.
/// </summary>
public sealed class SuggestionListOverlay : IRenderOverlay
{
    /// <summary>The most rows the list ever shows.</summary>
    public const int MaxRows = 8;

    // Width of the accent bar on the highlighted row, as reverse search draws it.
    const float accentWidth = 3f;

    readonly SuggestionListState state;
    readonly Func<int> screenRows;
    readonly Func<TerminalTheme, uint> dimText;

    SKPaint? paint;
    TerminalTheme? dimTheme;

    // The first item in view when the pane is too short to show them all. Kept between
    // frames, so moving the highlight inside the window does not scroll it.
    int firstItem;
    uint dim;

    /// <param name="screenRows">How many rows the pane shows, to decide above or below.</param>
    /// <param name="dimText">The overlays' dimmed text colour for a theme, solved for
    /// contrast - it lives with the Avalonia overlays, which this project cannot see.</param>
    public SuggestionListOverlay(
        SuggestionListState state,
        Func<int> screenRows,
        Func<TerminalTheme, uint> dimText
    )
    {
        this.state = state;
        this.screenRows = screenRows;
        this.dimText = dimText;
    }

    public int Priority => 500;

    public void Render(
        SKCanvas canvas,
        float canvasWidth,
        TerminalTheme theme,
        SKFont baseFont,
        SKTypeface typeface
    )
    {
        var list = state.Read();
        if (!list.IsOpen)
        {
            return;
        }

        var rows = PlaceRows(
            list.AnchorRow,
            screenRows(),
            list.Items.Count,
            list.Selected,
            firstItem
        );
        if (rows is not { } placed)
        {
            return;
        }

        firstItem = placed.FirstItem;
        paint ??= new SKPaint { IsAntialias = true };
        var cellWidth = baseFont.MeasureText("M");
        var cellHeight = baseFont.Size * 1.2f;
        var panel = Place(list, placed, canvasWidth, cellWidth, cellHeight);

        DrawPanel(canvas, panel, theme);

        canvas.Save();
        canvas.ClipRect(panel);
        var frame = new Frame(canvas, theme, baseFont, panel, cellWidth, cellHeight);
        for (var i = 0; i < placed.Count; i++)
        {
            var item = placed.FirstItem + i;
            DrawRow(frame, i, list.Items[item], item == list.Selected);
        }

        canvas.Restore();
    }

    /// <summary>
    /// Which rows the list takes. Below the prompt when all of it fits there; otherwise on
    /// whichever side has more room, cut to fit - never over the prompt line itself, never past
    /// the pane's edge. When the cut hides items, the window scrolls from
    /// <paramref name="firstItem"/> just far enough to show <paramref name="selected"/>.
    /// Null when neither side has a single row to spare.
    /// </summary>
    public static ListRows? PlaceRows(
        int anchorRow,
        int screenRows,
        int itemCount,
        int selected,
        int firstItem
    )
    {
        var wanted = Math.Min(itemCount, MaxRows);
        var below = screenRows - anchorRow - 1;
        var above = anchorRow;
        var useBelow = wanted <= below || below >= above;
        var count = Math.Min(wanted, useBelow ? below : above);
        if (count <= 0)
        {
            return null;
        }

        var first = Math.Clamp(firstItem, selected - count + 1, selected);
        first = Math.Clamp(first, 0, itemCount - count);
        var firstRow = useBelow ? anchorRow + 1 : anchorRow - count;
        return new ListRows(firstRow, count, first);
    }

    // One cell of padding either side of the longest command, the text starting at the anchor
    // column. Pushed back inside the pane when it would run off the right edge, and flipped
    // above the prompt when the rows below cannot hold it - see PlaceRows.
    // The width covers every item, not just those in view, so scrolling does not resize it.
    static SKRect Place(
        SuggestionListSnapshot list,
        ListRows rows,
        float canvasWidth,
        float cellWidth,
        float cellHeight
    )
    {
        var longest = 0;
        foreach (var item in list.Items)
        {
            longest = Math.Max(longest, item.Length);
        }

        var width = Math.Min((longest + 2) * cellWidth, canvasWidth);
        var left = Math.Clamp((list.AnchorColumn - 1) * cellWidth, 0, canvasWidth - width);

        var top = rows.FirstRow * cellHeight;
        return new SKRect(left, top, left + width, top + rows.Count * cellHeight);
    }

    // What every row of one frame shares.
    readonly record struct Frame(
        SKCanvas Canvas,
        TerminalTheme Theme,
        SKFont Font,
        SKRect Panel,
        float CellWidth,
        float CellHeight
    );

    void DrawRow(Frame frame, int index, string command, bool isSelected)
    {
        var (canvas, theme, font, panel, cellWidth, cellHeight) = frame;
        var top = panel.Top + index * cellHeight;
        if (isSelected)
        {
            var bottom = top + cellHeight;
            Fill(canvas, new SKRect(panel.Left, top, panel.Right, bottom), theme.Selection);
            Fill(
                canvas,
                new SKRect(panel.Left, top, panel.Left + accentWidth, bottom),
                theme.Palette[4]
            );
        }

        var textYOffset = cellHeight - (cellHeight - font.Size) / 2;
        paint!.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(isSelected ? theme.Foreground : Dim(theme));
        canvas.DrawText(command, panel.Left + cellWidth, top + textYOffset, font, paint);
    }

    void DrawPanel(SKCanvas canvas, SKRect panel, TerminalTheme theme)
    {
        Fill(canvas, panel, theme.Background);

        paint!.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 1;
        paint.Color = new SKColor(Dim(theme));
        canvas.DrawRect(panel, paint);
    }

    void Fill(SKCanvas canvas, SKRect rect, uint color)
    {
        paint!.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(color);
        canvas.DrawRect(rect, paint);
    }

    // Solving for contrast scans blends, so it runs once per theme rather than per frame.
    uint Dim(TerminalTheme theme)
    {
        if (!ReferenceEquals(theme, dimTheme))
        {
            dim = dimText(theme);
            dimTheme = theme;
        }

        return dim;
    }
}

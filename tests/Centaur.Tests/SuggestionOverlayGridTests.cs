using Centaur.Core.Terminal;
using Centaur.Rendering;
using SkiaSharp;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The ghost and the list draw on the same rows as the text they belong to. Both used to work
/// out a row's height as 1.2 times the font size, so at any other Line height setting they
/// drifted off the grid further with every row down the pane. These render through the real
/// <see cref="TerminalRenderer"/> at a non-default line height and check where the ink lands.
/// </summary>
public class SuggestionOverlayGridTests
{
    static readonly TerminalTheme theme = CatppuccinThemes.Macchiato;
    static readonly TerminalAppearance tall = new(LineHeight: 1.6f);

    [Fact]
    public void Ghost_AtATallLineHeight_DrawsInsideItsRow()
    {
        var state = new SuggestionState();
        state.Update("MMMM", 0, 3);

        using var renderer = new TerminalRenderer(theme, tall);
        using var bitmap = Render(renderer, new SuggestionOverlay(state));

        var (top, bottom) = InkRows(bitmap);
        Assert.True(top >= 0, "the ghost drew nothing");
        Assert.InRange(top, 3 * renderer.cellHeight, 4 * renderer.cellHeight);
        Assert.InRange(bottom, 3 * renderer.cellHeight, 4 * renderer.cellHeight);
    }

    [Fact]
    public void List_AtATallLineHeight_SpansExactlyTheRowsBelowThePrompt()
    {
        var list = new SuggestionListState();
        list.Open(["git status", "git stash"], 1, 1);

        using var renderer = new TerminalRenderer(theme, tall);
        var overlay = new SuggestionListOverlay(list, () => rows, t => t.Foreground);
        using var bitmap = Render(renderer, overlay);

        // Rows 2 and 3, from the outline's top edge to its bottom one.
        var (top, bottom) = InkRows(bitmap);
        Assert.InRange(top, 2 * renderer.cellHeight - 1, 2 * renderer.cellHeight + 1);
        Assert.InRange(bottom, 4 * renderer.cellHeight - 2, 4 * renderer.cellHeight + 1);
    }

    const int columns = 20;
    const int rows = 8;

    static SKBitmap Render(TerminalRenderer renderer, IRenderOverlay overlay)
    {
        var buffer = new ScreenBuffer(columns, rows, theme, enableScrollback: false);
        var width = (int)Math.Ceiling(columns * renderer.cellWidth);
        var height = (int)Math.Ceiling(rows * renderer.cellHeight);
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888));
        using var canvas = new SKCanvas(bitmap);
        renderer.Render(canvas, buffer, width, overlays: [overlay], cursorVisible: false);
        return bitmap;
    }

    // The first and last pixel rows holding anything but the background; -1 when none do.
    static (int top, int bottom) InkRows(SKBitmap bitmap)
    {
        var background = RenderProbe.ToColor(theme.Background);
        var top = -1;
        var bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (!RenderProbe.ColorsClose(bitmap.GetPixel(x, y), background, 8))
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                    break;
                }
            }
        }

        return (top, bottom);
    }
}

using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using SkiaSharp;

namespace Centaur.Rendering;

public class SuggestionOverlay : IRenderOverlay
{
    readonly SuggestionState state;
    SKPaint? ghostPaint;

    public int Priority => 500;

    public SuggestionOverlay(SuggestionState state)
    {
        this.state = state;
    }

    public void Render(SKCanvas canvas, float canvasWidth, TerminalTheme theme, CellGrid grid)
    {
        var (text, col, row) = state.Read();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        ghostPaint ??= new SKPaint { IsAntialias = true };
        ghostPaint.Color = new SKColor(theme.Palette[8]).WithAlpha(128);

        var x = col * grid.CellWidth;
        var y = row * grid.CellHeight + grid.TextYOffset;

        canvas.DrawText(text, x, y, grid.Font, ghostPaint);
    }
}

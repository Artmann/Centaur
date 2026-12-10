using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using SkiaSharp;

namespace Centaur.Rendering;

public interface IRenderOverlay : IProvider
{
    /// <param name="grid">The pane's cell metrics, as the text was laid out on them.</param>
    void Render(SKCanvas canvas, float canvasWidth, TerminalTheme theme, CellGrid grid);
}

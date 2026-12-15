using System.Globalization;
using System.Text;
using BenchmarkDotNet.Attributes;
using Centaur.Core.Terminal;
using Centaur.Rendering;
using SkiaSharp;

namespace Centaur.Benchmarks;

/// <summary>
/// One full frame of a large pane (240x70) drawn to an off-screen surface, the work
/// <see cref="TerminalRenderer"/> does on the compositor thread every time the pane repaints.
/// Glyphs are batched into one draw per (colour, font), so the screens differ in how many
/// distinct colours they hold: one, a handful, or one per cell.
/// </summary>
[MemoryDiagnoser]
public class RenderFrameBenchmarks
{
    const int columns = 240;
    const int rows = 70;

    readonly TerminalTheme theme = CatppuccinThemes.Macchiato;
    TerminalRenderer renderer = null!;
    SKSurface surface = null!;
    ScreenBuffer plain = null!;
    ScreenBuffer colored = null!;
    ScreenBuffer truecolor = null!;

    [GlobalSetup]
    public void Setup()
    {
        renderer = new TerminalRenderer(theme);
        surface = SKSurface.Create(
            new SKImageInfo(
                (int)Math.Ceiling(columns * renderer.cellWidth),
                (int)Math.Ceiling(rows * renderer.cellHeight)
            )
        );
        plain = Fill((_, _) => "");
        colored = Fill((x, _) => $"\x1b[{31 + x / 8 % 7}m");
        truecolor = Fill((x, y) => $"\x1b[38;2;{x};{y * 3};{(x + y) % 256}m");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        surface.Dispose();
        renderer.Dispose();
    }

    [Benchmark]
    public void PlainScreen() =>
        renderer.Render(surface.Canvas, plain, surface.Canvas.DeviceClipBounds.Width);

    [Benchmark]
    public void SixteenColorScreen() =>
        renderer.Render(surface.Canvas, colored, surface.Canvas.DeviceClipBounds.Width);

    [Benchmark]
    public void TruecolorScreen() =>
        renderer.Render(surface.Canvas, truecolor, surface.Canvas.DeviceClipBounds.Width);

    ScreenBuffer Fill(Func<int, int, string> styleAt)
    {
        var buffer = new ScreenBuffer(columns, rows, theme, enableScrollback: false);
        var parser = new VtParser(buffer, theme);
        var text = new StringBuilder();
        for (var y = 0; y < rows; y++)
        {
            text.Append(CultureInfo.InvariantCulture, $"\x1b[{y + 1};1H");
            for (var x = 0; x < columns; x++)
            {
                text.Append(styleAt(x, y)).Append((char)('a' + (x + y) % 26));
            }
        }

        parser.Process(Encoding.ASCII.GetBytes(text.ToString()));
        return buffer;
    }
}

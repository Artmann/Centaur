using Centaur.Core.Terminal;
using Centaur.Rendering;
using SkiaSharp;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// A pane's renderer is disposed on the UI thread when the pane closes, or when a font
/// setting replaces it, while Avalonia's compositor thread may still be drawing the frame it
/// was last handed. Drawing with a freed SKFont is an access violation that takes the whole
/// app down, so a frame that arrives after disposal must draw nothing.
/// </summary>
public class TerminalRendererDisposalTests
{
    static readonly TerminalTheme theme = CatppuccinThemes.Macchiato;

    [Fact]
    public void Render_AfterDispose_DrawsNothingInsteadOfTouchingFreedFonts()
    {
        var buffer = Text("closing pane");
        var renderer = new TerminalRenderer(theme);
        using var bitmap = new SKBitmap(new SKImageInfo(200, 50, SKColorType.Rgba8888));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Magenta);

        renderer.Dispose();
        renderer.Render(canvas, buffer, 200);

        Assert.Equal(SKColors.Magenta, bitmap.GetPixel(5, 5));
    }

    [Fact]
    public async Task Dispose_WhileAnotherThreadIsRendering_NeverCrashes()
    {
        var buffer = Text("closing pane while it draws");
        using var bitmap = new SKBitmap(new SKImageInfo(400, 100, SKColorType.Rgba8888));

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var renderer = new TerminalRenderer(theme);
            using var started = new ManualResetEventSlim();
            var drawing = Task.Run(() =>
            {
                using var canvas = new SKCanvas(bitmap);
                started.Set();
                for (var frame = 0; frame < 20; frame++)
                {
                    renderer.Render(canvas, buffer, 400);
                }
            });

            started.Wait();
            renderer.Dispose();
            await drawing;
        }
    }

    static ScreenBuffer Text(string text)
    {
        var buffer = new ScreenBuffer(40, 3, theme);
        foreach (var c in text)
        {
            buffer.Write(c);
        }
        return buffer;
    }
}

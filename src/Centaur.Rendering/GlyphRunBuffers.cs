using SkiaSharp;

namespace Centaur.Rendering;

/// <summary>
/// Per-frame scratch arrays for glyph collection and colour-batched drawing. Sized to one
/// grid's worth of cells and grown in place, so a steady-state frame allocates nothing.
/// Owned by <see cref="TerminalRenderer"/> and only ever touched on the render thread.
/// </summary>
internal sealed class GlyphRunBuffers
{
    // Filled by the collect pass, one entry per visible glyph. The font is the (typeface, bold,
    // italic) variant the glyph is drawn with, so it also carries the cell's SGR styling.
    public ushort[] glyphs = [];
    public SKPoint[] positions = [];
    public uint[] colors = [];
    public SKFont[] fonts = [];

    // The batching pass: which run each glyph belongs to, and each run's colour, font and
    // start in the run arrays. A run is one DrawText call, so there are at most as many runs
    // as glyphs.
    public int[] runOf = [];
    public int[] runStarts = [];
    public uint[] runColors = [];
    public SKFont[] runFonts = [];

    // Every glyph again, grouped so each run is one contiguous slice.
    public ushort[] runGlyphs = [];
    public SKPoint[] runPositions = [];

    int capacity;

    public void Ensure(int cellCount)
    {
        if (capacity >= cellCount)
        {
            return;
        }

        capacity = cellCount;
        glyphs = new ushort[cellCount];
        positions = new SKPoint[cellCount];
        colors = new uint[cellCount];
        runOf = new int[cellCount];
        runStarts = new int[cellCount + 1];
        runColors = new uint[cellCount];
        runFonts = new SKFont[cellCount];
        fonts = new SKFont[cellCount];
        runGlyphs = new ushort[cellCount];
        runPositions = new SKPoint[cellCount];
    }
}

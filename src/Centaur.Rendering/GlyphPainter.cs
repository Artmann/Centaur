using Centaur.Core.Terminal;
using SkiaSharp;

namespace Centaur.Rendering;

/// <summary>What a <see cref="GlyphPainter.Collect"/> pass found in the grid: how many glyphs
/// to draw, plus the two things the rest of the frame needs to know about cells that carry no
/// glyph of their own.</summary>
internal readonly record struct GlyphCollection(int count, bool hasBlinking, bool hasDecorations);

/// <summary>
/// Turns cells into drawn glyphs: resolves a font per character - the fallback typeface for
/// codepoints the primary font lacks, in the synthetic bold/italic variant the cell asks for -
/// collects the visible glyphs of a grid into flat scratch arrays, then emits them batched by
/// (colour, font) so a full screen costs a handful of DrawText calls rather than one per cell.
/// </summary>
internal sealed class GlyphPainter : IDisposable
{
    readonly SKFont font;
    readonly FontFallbackResolver fallbacks;
    readonly GlyphRunBuffers buffers = new();
    readonly Dictionary<(uint Color, SKFont Font), int> runIndex = new();
    readonly SKTextBlobBuilder blobBuilder = new();
    readonly SKPaint paint = new() { IsAntialias = true };
    readonly float cellWidth;
    readonly float cellHeight;
    readonly float textYOffset;

    public GlyphPainter(SKFont font, float cellWidth, float cellHeight, float textYOffset)
    {
        this.font = font;
        this.cellWidth = cellWidth;
        this.cellHeight = cellHeight;
        this.textYOffset = textYOffset;
        fallbacks = new FontFallbackResolver(font);
    }

    /// <summary>Test hook: has the background fallback resolver answered for this codepoint?</summary>
    internal bool IsFallbackResolved(char c) => fallbacks.IsResolved(c);

    /// <summary>Gathers every drawable cell of the grid into the scratch arrays, reporting how
    /// many glyphs <see cref="DrawCollected"/> should emit.</summary>
    public GlyphCollection Collect(ScreenBuffer buffer, TextSelection? selection, bool blinkVisible)
    {
        buffers.Ensure(buffer.columns * buffer.rows);

        var count = 0;
        var blinking = false;
        var decorated = false;

        for (var y = 0; y < buffer.rows; y++)
        {
            var row = buffer.GetRow(y);
            var py = y * cellHeight + textYOffset;

            for (var x = 0; x < buffer.columns; x++)
            {
                var cell = row[x];
                blinking |= cell.blink;
                decorated |= IsDecorated(cell);

                if (!HasVisibleGlyph(cell, blinkVisible))
                {
                    continue;
                }

                var glyphFont = fallbacks.GetFont(
                    fallbacks.ResolveTypeface(cell.character),
                    cell.bold,
                    cell.italic
                );
                buffers.glyphs[count] = glyphFont.GetGlyph(cell.character);
                buffers.fonts[count] = glyphFont;
                buffers.positions[count] = new SKPoint(x * cellWidth, py);
                buffers.colors[count] = CellColors.Foreground(cell, x, y, selection);
                count++;
            }
        }

        return new GlyphCollection(count, blinking, decorated);
    }

    /// <summary>Whether the cell carries a stroke that is drawn even when its glyph is not.</summary>
    static bool IsDecorated(Cell cell) =>
        cell.underline != UnderlineStyle.None || cell.strikethrough || cell.overline;

    /// <summary>Blank cells carry no glyph, SGR 8 conceals it, and a blinking cell drops it for
    /// the off half of the blink cycle - but all three can still be decorated.</summary>
    static bool HasVisibleGlyph(Cell cell, bool blinkVisible) =>
        cell.character > ' ' && !cell.invisible && (blinkVisible || !cell.blink);

    /// <summary>Draws the collected glyphs, one text blob per (colour, font) run, in the order
    /// each run first appears. Grouping is a counting sort, linear in the glyph count: a
    /// truecolor screen can give every cell its own colour, and a scan per run was quadratic.</summary>
    public void DrawCollected(SKCanvas canvas, int count)
    {
        var runs = AssignRuns(count);

        // Turn per-run counts into start offsets, then deal each glyph into its run's slice.
        var offset = 0;
        for (var r = 0; r < runs; r++)
        {
            var size = buffers.runStarts[r];
            buffers.runStarts[r] = offset;
            offset += size;
        }
        buffers.runStarts[runs] = offset;

        for (var i = 0; i < count; i++)
        {
            var at = buffers.runStarts[buffers.runOf[i]]++;
            buffers.runGlyphs[at] = buffers.glyphs[i];
            buffers.runPositions[at] = buffers.positions[i];
        }

        // Dealing advanced each start to the next run's, so run r now begins where r-1 ended.
        var begin = 0;
        for (var r = 0; r < runs; r++)
        {
            var finish = buffers.runStarts[r];
            DrawRun(canvas, buffers.runFonts[r], begin, finish - begin, buffers.runColors[r]);
            begin = finish;
        }
    }

    // Numbers the distinct (colour, font) pairs in order of first appearance, recording each
    // glyph's run and counting the glyphs per run into runStarts.
    int AssignRuns(int count)
    {
        runIndex.Clear();
        var runs = 0;
        var lastRun = -1;
        var lastColor = 0u;
        SKFont? lastFont = null;

        for (var i = 0; i < count; i++)
        {
            var color = buffers.colors[i];
            var glyphFont = buffers.fonts[i];

            // Neighbouring cells usually share a style, so skip the lookup for them.
            if (lastRun < 0 || color != lastColor || !ReferenceEquals(glyphFont, lastFont))
            {
                if (!runIndex.TryGetValue((color, glyphFont), out lastRun))
                {
                    lastRun = runs++;
                    runIndex[(color, glyphFont)] = lastRun;
                    buffers.runColors[lastRun] = color;
                    buffers.runFonts[lastRun] = glyphFont;
                    buffers.runStarts[lastRun] = 0;
                }
                lastColor = color;
                lastFont = glyphFont;
            }

            buffers.runOf[i] = lastRun;
            buffers.runStarts[lastRun]++;
        }

        return runs;
    }

    /// <summary>Draws a single cell's glyph at a grid position - the inverted glyph under the
    /// cursor, which keeps the cell's own bold/italic styling.</summary>
    public void DrawGlyph(SKCanvas canvas, Cell cell, int column, int row, uint color)
    {
        var glyphFont = fallbacks.GetFont(
            fallbacks.ResolveTypeface(cell.character),
            cell.bold,
            cell.italic
        );
        buffers.runGlyphs[0] = glyphFont.GetGlyph(cell.character);
        buffers.runPositions[0] = new SKPoint(column * cellWidth, row * cellHeight + textYOffset);
        DrawRun(canvas, glyphFont, 0, 1, color);
    }

    /// <summary>Draws a plain string in the primary font - overlay chrome, not grid content.</summary>
    public void DrawText(SKCanvas canvas, string text, float x, float y, uint color)
    {
        paint.Color = new SKColor(color);
        canvas.DrawText(text, x, y, font, paint);
    }

    void DrawRun(SKCanvas canvas, SKFont runFont, int start, int count, uint color)
    {
        if (count == 0)
        {
            return;
        }

        var run = blobBuilder.AllocatePositionedRun(runFont, count);
        run.SetGlyphs(buffers.runGlyphs.AsSpan(start, count));
        run.SetPositions(buffers.runPositions.AsSpan(start, count));

        using var blob = blobBuilder.Build();
        if (blob != null)
        {
            paint.Color = new SKColor(color);
            canvas.DrawText(blob, 0, 0, paint);
        }
    }

    public void Dispose()
    {
        fallbacks.Dispose();
        blobBuilder.Dispose();
        paint.Dispose();
    }
}

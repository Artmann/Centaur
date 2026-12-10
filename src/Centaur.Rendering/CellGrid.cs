using SkiaSharp;

namespace Centaur.Rendering;

/// <summary>
/// The grid a pane lays its text out on, as the renderer measured it. Overlays draw on the same
/// rows as the text beneath them, so they take these numbers rather than working out their own
/// from the font - the cell height depends on the Line height setting, which the font does not
/// know about.
/// </summary>
/// <param name="Font">The terminal's font.</param>
/// <param name="Typeface">The typeface behind <paramref name="Font"/>, for overlays that build
/// a font of their own size.</param>
/// <param name="CellWidth">Width of one column, in pixels.</param>
/// <param name="CellHeight">Height of one row, in pixels.</param>
/// <param name="TextYOffset">Distance from the top of a row to its text baseline.</param>
public readonly record struct CellGrid(
    SKFont Font,
    SKTypeface Typeface,
    float CellWidth,
    float CellHeight,
    float TextYOffset
);

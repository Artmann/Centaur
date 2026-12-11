using Avalonia.Controls;

namespace Centaur.App.Splits;

/// <summary>
/// The surface one pane occupies: its terminal, with whatever overlays cover just that pane
/// stacked on top. It is what the split grid holds, so an overlay added here is laid out in
/// the pane's own cell and moves with the pane when it is split or promoted.
///
/// Overlays used to go into the terminal's parent instead. Unsplit, that was the whole tab;
/// split, it was the shared grid, where an overlay with no cell of its own fell into the
/// first one - so Ctrl+R in the right pane drew its search over the left.
/// </summary>
public sealed class PaneHost : Panel
{
    public PaneHost(Control content)
    {
        Children.Add(content);
    }

    public void AddOverlay(Control overlay)
    {
        Children.Add(overlay);
    }
}

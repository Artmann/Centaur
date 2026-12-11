using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Centaur.App.Splits;
using Xunit;

namespace Centaur.Tests;

/// <summary>A pane's overlays - reverse search - must cover that pane and nothing else, however
/// the pane is split.</summary>
public class PaneHostTests
{
    [AvaloniaFact]
    public void Overlay_covers_its_own_pane_in_a_split()
    {
        var left = new PaneHost(new Border());
        var right = new PaneHost(new Border());
        var split = new SplitPane(
            Orientation.Horizontal,
            new LeafPane(new FakePaneTerminal(left)),
            new LeafPane(new FakePaneTerminal(right))
        );
        var window = new Window
        {
            Width = 1000,
            Height = 600,
            Content = split.View,
        };
        window.Show();

        var overlay = new Border();
        right.AddOverlay(overlay);
        window.UpdateLayout();

        Assert.Equal(BoundsInWindow(right, window), BoundsInWindow(overlay, window));
    }

    [AvaloniaFact]
    public void Overlay_stays_with_its_pane_after_the_pane_is_split()
    {
        var hosts = new List<PaneHost>();
        var tree = new PaneTree(_ =>
        {
            var host = new PaneHost(new Border());
            hosts.Add(host);
            return new FakePaneTerminal(host);
        });
        var window = new Window
        {
            Width = 1000,
            Height = 600,
            Content = tree.RootView,
        };
        window.Show();

        var original = (LeafPane)tree.Root;
        tree.Split(original, SplitDirection.Left);
        var overlay = new Border();
        hosts[0].AddOverlay(overlay);
        window.UpdateLayout();

        Assert.Equal(BoundsInWindow(hosts[0], window), BoundsInWindow(overlay, window));
        Assert.True(BoundsInWindow(overlay, window).X > 0);
    }

    static Rect BoundsInWindow(Control control, Window window)
    {
        var origin = control.TranslatePoint(new Point(0, 0), window)!.Value;
        return new Rect(origin, control.Bounds.Size);
    }
}

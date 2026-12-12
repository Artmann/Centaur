using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Centaur.Core.Terminal;

namespace Centaur.App;

/// <summary>
/// The scrolling list of history matches inside the reverse-search overlay.
///
/// Owns the rows and their selected/unselected look; the overlay above it owns the
/// search bar and the key handling, and drives this through Rebuild and UpdateSelection.
///
/// Only the rows that fit are ever built. History runs to thousands of commands, and a
/// control per command made opening the overlay, and every keystroke in it, wait on
/// thousands of controls being created and laid out. Rows are a fixed height so the number
/// that fit is known without measuring any of them.
/// </summary>
sealed class ReverseSearchResultsList
{
    const double rowHeight = 32;
    const double topPadding = 8;
    const double bottomPadding = 6;
    const int wheelRows = 3;

    readonly ReverseSearchState state;
    readonly StackPanel panel;
    readonly Panel viewport;

    OverlayTheme? colors;

    // Index into the filtered results of the row at the top of the viewport.
    int first;

    public ReverseSearchResultsList(ReverseSearchState state)
    {
        this.state = state;

        // Bottom-aligned: the newest, best matches sit next to the search bar.
        panel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, topPadding, 0, bottomPadding),
        };

        // Transparent rather than null, so the wheel is hit-tested over the gaps between rows.
        viewport = new Panel { Background = Brushes.Transparent, ClipToBounds = true };
        viewport.Children.Add(panel);
        viewport.SizeChanged += (_, _) => OnViewportResized();
        viewport.PointerWheelChanged += OnWheel;
    }

    public Control View => viewport;

    // How many rows fit. Zero until the first layout pass, which is followed by a resize.
    int Capacity =>
        (int)Math.Floor((viewport.Bounds.Height - topPadding - bottomPadding) / rowHeight);

    public void ApplyTheme(OverlayTheme theme)
    {
        colors = theme;
    }

    /// <summary>Rebuilds the rows from the current filter results, showing the selection.</summary>
    public void Rebuild()
    {
        // From the end, so a short step back to the selection lands on the newest matches.
        first = int.MaxValue;
        RevealSelected();
        Render();
    }

    /// <summary>Repaints the rows after the selection moved, scrolling to it if needed.</summary>
    public void UpdateSelection()
    {
        var before = first;
        RevealSelected();
        if (first != before)
        {
            Render();
            return;
        }

        for (int i = 0; i < panel.Children.Count; i++)
        {
            if (panel.Children[i] is Border row)
            {
                PaintRow(row, first + i == state.SelectedIndex);
            }
        }
    }

    void RevealSelected()
    {
        first = ListWindow.Reveal(
            first,
            state.SelectedIndex,
            state.FilteredResults.Count,
            Capacity
        );
    }

    void OnViewportResized()
    {
        RevealSelected();
        Render();
    }

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        // Wheel up shows older commands, which are the earlier rows.
        var delta = -Math.Sign(e.Delta.Y) * wheelRows;
        var scrolled = ListWindow.Scroll(first, delta, state.FilteredResults.Count, Capacity);
        e.Handled = true;
        if (scrolled != first)
        {
            first = scrolled;
            Render();
        }
    }

    void Render()
    {
        panel.Children.Clear();

        if (state.TotalCount == 0)
        {
            panel.Children.Add(EmptyMessage("No command history yet"));
            return;
        }

        if (state.FilteredResults.Count == 0)
        {
            panel.Children.Add(EmptyMessage("No matches"));
            return;
        }

        var end = Math.Min(state.FilteredResults.Count, first + Capacity);
        for (int i = first; i < end; i++)
        {
            panel.Children.Add(CreateRow(state.FilteredResults[i], i == state.SelectedIndex));
        }
    }

    Border CreateRow(FilteredCommand item, bool isSelected)
    {
        var text = new TextBlock
        {
            FontSize = 14,
            FontFamily = OverlayControls.MonoFont,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (item.MatchResult == null)
        {
            text.Text = item.Command;
        }
        else
        {
            AddHighlightedRuns(text, item.Command, item.MatchResult.MatchedIndices);
        }

        var row = new Border
        {
            Height = rowHeight,
            Padding = new Thickness(16, 0),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Child = text,
        };

        PaintRow(row, isSelected);
        return row;
    }

    // One Run per stretch of matched or unmatched characters; a matched stretch's bold weight
    // is also how PaintRow knows to leave its colour alone.
    void AddHighlightedRuns(TextBlock text, string command, IEnumerable<int> matchedIndices)
    {
        var matched = new HashSet<int>(matchedIndices);
        var start = 0;
        while (start < command.Length)
        {
            var isMatch = matched.Contains(start);
            var stop = start + 1;
            while (stop < command.Length && matched.Contains(stop) == isMatch)
            {
                stop++;
            }

            var run = new Run(command[start..stop]);
            if (isMatch)
            {
                run.Foreground = colors?.Accent;
                run.FontWeight = FontWeight.Bold;
            }
            text.Inlines!.Add(run);
            start = stop;
        }
    }

    /// <summary>Applies the selected or unselected look to one row in place.</summary>
    void PaintRow(Border row, bool isSelected)
    {
        row.Background = isSelected ? colors?.Selection : Brushes.Transparent;
        row.BorderBrush = isSelected ? colors?.Accent : Brushes.Transparent;

        if (row.Child is not TextBlock text)
        {
            return;
        }

        var brush = isSelected ? colors?.Foreground : colors?.Dim;
        if (text.Inlines is not { Count: > 0 } inlines)
        {
            text.Foreground = brush;
            return;
        }

        foreach (var inline in inlines)
        {
            if (inline is Run run && run.FontWeight != FontWeight.Bold)
            {
                run.Foreground = brush;
            }
        }
    }

    TextBlock EmptyMessage(string message) =>
        new()
        {
            Text = message,
            Foreground = colors?.Dim,
            FontSize = 14,
            FontFamily = OverlayControls.MonoFont,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 40),
        };
}

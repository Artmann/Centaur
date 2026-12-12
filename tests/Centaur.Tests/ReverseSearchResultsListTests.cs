using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Centaur.App;
using Centaur.Core.Hosting;
using Centaur.Core.Terminal;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The reverse-search list is held to the size of the pane, not the size of the history: a few
/// thousand recorded commands used to mean a few thousand controls rebuilt on every keystroke.
/// </summary>
public class ReverseSearchResultsListTests
{
    const int historySize = 4000;

    readonly ReverseSearchState state = new();
    readonly List<string> commands = Enumerable
        .Range(0, historySize)
        .Select(i => $"command {i}")
        .ToList();

    [AvaloniaFact]
    public void Rebuild_builds_only_the_rows_that_fit_ending_on_the_newest()
    {
        var list = Show("");

        var rows = Rows(list);

        Assert.InRange(rows.Count, 5, 40);
        Assert.Equal($"command {historySize - 1}", rows[^1]);
        Assert.Equal($"command {historySize - rows.Count}", rows[0]);
    }

    [AvaloniaFact]
    public void Moving_the_selection_above_the_rows_shown_brings_it_onto_the_first_row()
    {
        var list = Show("");
        var shown = Rows(list).Count;

        for (var i = 0; i < shown + 2; i++)
        {
            state.MoveSelection(-1);
            list.UpdateSelection();
        }

        var rows = Rows(list);
        Assert.Equal(shown, rows.Count);
        Assert.Equal(state.SelectedCommand!.Command, rows[0]);
    }

    [AvaloniaFact]
    public void Wrapping_past_the_newest_shows_the_oldest()
    {
        var list = Show("");

        state.MoveSelection(1);
        list.UpdateSelection();

        Assert.Equal("command 0", Rows(list)[0]);
    }

    [AvaloniaFact]
    public void A_match_is_highlighted_as_one_run_not_one_per_character()
    {
        var list = Show("command 39");

        var newest = list
            .View.GetVisualDescendants()
            .OfType<TextBlock>()
            .Last(t => t.Inlines is { Count: > 0 });

        Assert.Equal(state.SelectedCommand!.Command, newest.Inlines!.Text);
        Assert.InRange(newest.Inlines!.Count, 1, 2);
    }

    ReverseSearchResultsList Show(string query)
    {
        var list = new ReverseSearchResultsList(state);
        list.ApplyTheme(new OverlayTheme(new CatppuccinThemeProvider().GetThemes()[0].Theme));
        var window = new Window
        {
            Width = 800,
            Height = 600,
            Content = list.View,
        };
        window.Show();

        state.UpdateQuery(commands, query);
        list.Rebuild();
        window.UpdateLayout();
        return list;
    }

    static List<string> Rows(ReverseSearchResultsList list) =>
        list
            .View.GetVisualDescendants()
            .OfType<TextBlock>()
            .Select(t => t.Inlines is { Count: > 0 } inlines ? inlines.Text ?? "" : t.Text ?? "")
            .ToList();
}

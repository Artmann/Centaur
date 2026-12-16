using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Centaur.App.Splits;
using Xunit;

namespace Centaur.Tests;

public class PaneTreeTests
{
    [AvaloniaFact]
    public void Initial_tree_is_single_leaf_focused_on_first_terminal()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();

        Assert.Single(created);
        var leaf = Assert.IsType<LeafPane>(tree.Root);
        Assert.Same(created[0], leaf.Terminal);
        Assert.Same(leaf, tree.FocusedLeaf);
    }

    [AvaloniaFact]
    public void Initial_rootView_contains_terminal_view()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();

        Assert.Single(tree.RootView.Children);
        Assert.Same(created[0].View, tree.RootView.Children[0]);
    }

    [AvaloniaTheory]
    [InlineData(SplitDirection.Right, Orientation.Horizontal, true)]
    [InlineData(SplitDirection.Down, Orientation.Vertical, true)]
    [InlineData(SplitDirection.Left, Orientation.Horizontal, false)]
    [InlineData(SplitDirection.Up, Orientation.Vertical, false)]
    public void Split_creates_expected_orientation_and_order(
        SplitDirection direction,
        Orientation expectedOrientation,
        bool newGoesSecond
    )
    {
        var (tree, _) = FakePaneTerminal.BuildTree();
        var original = (LeafPane)tree.Root;

        tree.Split(original, direction);

        var split = Assert.IsType<SplitPane>(tree.Root);
        Assert.Equal(expectedOrientation, split.Orientation);
        if (newGoesSecond)
        {
            Assert.Same(original, split.First);
            Assert.IsType<LeafPane>(split.Second);
        }
        else
        {
            Assert.IsType<LeafPane>(split.First);
            Assert.Same(original, split.Second);
        }
    }

    [AvaloniaFact]
    public void Split_focuses_and_calls_Focus_on_new_terminal()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var fired = 0;
        tree.FocusedLeafChanged += () => fired++;

        tree.Split((LeafPane)tree.Root, SplitDirection.Right);

        Assert.Equal(2, created.Count);
        var newTerminal = created[1];
        Assert.Equal(1, newTerminal.FocusCalls);
        Assert.Same(newTerminal, tree.FocusedLeaf.Terminal);
        Assert.Equal(1, fired);
    }

    [AvaloniaFact]
    public void Split_replaces_root_view_with_split_grid()
    {
        var (tree, _) = FakePaneTerminal.BuildTree();
        var original = (LeafPane)tree.Root;

        tree.Split(original, SplitDirection.Right);

        Assert.Single(tree.RootView.Children);
        var grid = Assert.IsType<Grid>(tree.RootView.Children[0]);
        Assert.Same(((SplitPane)tree.Root).GridView, grid);
        Assert.Contains(original.View, grid.Children);
    }

    [AvaloniaFact]
    public void Nested_split_in_first_slot_keeps_grandparent_intact()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var initial = (LeafPane)tree.Root;

        tree.Split(initial, SplitDirection.Right); // Root = Split(initial, B)
        var rootSplit = (SplitPane)tree.Root;
        var sibling = (LeafPane)rootSplit.Second;

        tree.Split(initial, SplitDirection.Down); // initial is now in a nested vertical split

        // Root unchanged
        Assert.Same(rootSplit, tree.Root);
        // First slot now holds a vertical SplitPane containing the old initial leaf
        var nested = Assert.IsType<SplitPane>(rootSplit.First);
        Assert.Equal(Orientation.Vertical, nested.Orientation);
        Assert.Same(initial, nested.First);
        Assert.Same(created[2], ((LeafPane)nested.Second).Terminal);
        // Sibling untouched
        Assert.Same(sibling, rootSplit.Second);
        // Nested grid is correctly placed inside the parent grid
        Assert.Contains(nested.View, rootSplit.GridView.Children);
    }

    [AvaloniaFact]
    public void Nested_split_in_second_slot_replaces_only_the_second_child()
    {
        var (tree, _) = FakePaneTerminal.BuildTree();
        var initial = (LeafPane)tree.Root;

        tree.Split(initial, SplitDirection.Right);
        var rootSplit = (SplitPane)tree.Root;
        var rightLeaf = (LeafPane)rootSplit.Second;

        tree.Split(rightLeaf, SplitDirection.Up);

        Assert.Same(initial, rootSplit.First);
        var nested = Assert.IsType<SplitPane>(rootSplit.Second);
        Assert.Equal(Orientation.Vertical, nested.Orientation);
        Assert.Same(rightLeaf, nested.Second);
    }

    [AvaloniaFact]
    public void LeafFor_finds_leaf_by_terminal_identity()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var initial = (LeafPane)tree.Root;
        tree.Split(initial, SplitDirection.Right);

        Assert.Same(initial, tree.LeafFor(created[0]));
        Assert.NotNull(tree.LeafFor(created[1]));
        Assert.Null(tree.LeafFor(new FakePaneTerminal()));
    }

    [AvaloniaFact]
    public void Close_only_leaf_returns_true_and_disposes_it()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var only = (LeafPane)tree.Root;

        var empty = tree.Close(only);

        Assert.True(empty);
        Assert.True(created[0].Closed);
        Assert.Empty(tree.RootView.Children);
    }

    [AvaloniaFact]
    public void Close_one_of_two_leaves_promotes_sibling_to_root()
    {
        var (tree, created, first, second) = SplitRight();

        var empty = tree.Close(second);

        Assert.False(empty);
        Assert.Same(first, tree.Root);
        Assert.True(created[1].Closed);
        Assert.False(created[0].Closed);
        Assert.Single(tree.RootView.Children);
        Assert.Same(first.View, tree.RootView.Children[0]);
    }

    [AvaloniaFact]
    public void Close_in_nested_split_promotes_sibling_into_grandparent_slot()
    {
        var (tree, _, initial, rightLeaf) = SplitRight();
        var rootSplit = (SplitPane)tree.Root;
        tree.Split(rightLeaf, SplitDirection.Down);
        var rightSplit = (SplitPane)rootSplit.Second;
        var bottomLeaf = (LeafPane)rightSplit.Second;

        tree.Close(rightLeaf); // collapse the right vertical split

        // The right subtree now is just bottomLeaf, sitting in rootSplit.Second
        Assert.Same(bottomLeaf, rootSplit.Second);
        Assert.Same(initial, rootSplit.First);
        Assert.Contains(bottomLeaf.View, rootSplit.GridView.Children);
        Assert.DoesNotContain(rightSplit.View, rootSplit.GridView.Children);
    }

    [AvaloniaFact]
    public void Close_focused_leaf_moves_focus_to_first_leaf_of_sibling_subtree()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var first = (LeafPane)tree.Root;
        tree.Split(first, SplitDirection.Right); // focus now on the new (right) leaf
        var second = (LeafPane)((SplitPane)tree.Root).Second;
        tree.Split(second, SplitDirection.Down); // focus now on the new (bottom-right) leaf
        var focused = tree.FocusedLeaf;
        Assert.Same(created[2], focused.Terminal);
        var siblingOfFocused = ((SplitPane)((SplitPane)tree.Root).Second).First;

        tree.Close(focused);

        // Sibling (the top-right leaf) should now be focused
        Assert.Same(siblingOfFocused, tree.FocusedLeaf);
        Assert.True(((FakePaneTerminal)((LeafPane)siblingOfFocused).Terminal).FocusCalls >= 1);
    }

    [AvaloniaFact]
    public void Close_unfocused_leaf_keeps_focus_where_it_was()
    {
        var (tree, _) = FakePaneTerminal.BuildTree();
        var first = (LeafPane)tree.Root;
        tree.Split(first, SplitDirection.Right);
        var second = (LeafPane)((SplitPane)tree.Root).Second;
        // focus is currently on `second` (the newly split pane)

        tree.Close(first);

        Assert.Same(second, tree.FocusedLeaf);
    }

    [AvaloniaFact]
    public void GotFocus_event_updates_focused_leaf_and_fires_change()
    {
        var (tree, _) = FakePaneTerminal.BuildTree();
        var first = (LeafPane)tree.Root;
        tree.Split(first, SplitDirection.Right); // FocusedLeaf is now `second`
        var changes = 0;
        tree.FocusedLeafChanged += () => changes++;

        ((FakePaneTerminal)first.Terminal).RaiseGotFocus();

        Assert.Same(first, tree.FocusedLeaf);
        Assert.Equal(1, changes);
    }

    [AvaloniaFact]
    public void DisposeAll_closes_every_terminal_and_clears_root_view()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var initial = (LeafPane)tree.Root;
        tree.Split(initial, SplitDirection.Right);
        var rightLeaf = (LeafPane)((SplitPane)tree.Root).Second;
        tree.Split(rightLeaf, SplitDirection.Down);

        tree.DisposeAll();

        Assert.Equal(3, created.Count);
        Assert.All(created, t => Assert.True(t.Closed));
        Assert.Empty(tree.RootView.Children);
    }

    [AvaloniaFact]
    public void Constructor_honors_initial_working_directory()
    {
        var (tree, created) = FakePaneTerminal.BuildTree(@"C:\repo");

        Assert.Equal(@"C:\repo", created[0].WorkingDirectory);
        Assert.Equal(@"C:\repo", ((LeafPane)tree.Root).Terminal.WorkingDirectory);
    }

    [AvaloniaFact]
    public void Split_returns_new_leaf_and_honors_working_directory()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var original = (LeafPane)tree.Root;

        var newLeaf = tree.Split(original, SplitDirection.Right, workingDirectory: @"C:\new");

        Assert.Same(newLeaf, ((SplitPane)tree.Root).Second);
        Assert.Same(created[1], newLeaf.Terminal);
        Assert.Equal(@"C:\new", created[1].WorkingDirectory);
    }

    [AvaloniaFact]
    public void SplitFromPane_starts_the_new_pane_where_the_split_one_is()
    {
        // The start-directory setting is for new tabs. A split continues the pane it came
        // from, so it must not reopen in the last folder or the home folder.
        var (tree, created) = FakePaneTerminal.BuildTree(@"C:\start");
        var original = (LeafPane)tree.Root;
        created[0].ChangeWorkingDirectory(@"C:\repo\src");

        var newLeaf = tree.SplitFromPane(original, SplitDirection.Down);

        Assert.Same(created[1], newLeaf.Terminal);
        Assert.Equal(@"C:\repo\src", created[1].WorkingDirectory);
    }

    /// <summary>
    /// Builds a tree and splits the root to the right, the setup most of these tests start from.
    /// Returns the original (left) leaf and the new (right) leaf, which is the focused one.
    /// </summary>
    static (
        PaneTree tree,
        List<FakePaneTerminal> created,
        LeafPane left,
        LeafPane right
    ) SplitRight()
    {
        var (tree, created) = FakePaneTerminal.BuildTree();
        var left = (LeafPane)tree.Root;
        tree.Split(left, SplitDirection.Right);
        var right = (LeafPane)((SplitPane)tree.Root).Second;
        return (tree, created, left, right);
    }
}

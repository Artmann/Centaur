namespace Centaur.Core.Terminal;

/// <summary>One consistent reading of the picker list, taken under its lock.</summary>
public readonly record struct SuggestionListSnapshot(
    bool IsOpen,
    IReadOnlyList<string> Items,
    int Selected,
    int AnchorColumn,
    int AnchorRow
)
{
    /// <summary>The highlighted command, or null when the list is closed.</summary>
    public string? SelectedItem => IsOpen ? Items[Selected] : null;
}

/// <summary>
/// The list of alternative commands opened with Down while a ghost is showing: what it lists,
/// which row is highlighted, and the cell it hangs off.
///
/// Written on the UI thread and closed from the PTY thread when a prompt ends, and read by
/// the renderer, so every access goes through one lock.
/// </summary>
public sealed class SuggestionListState
{
    readonly object syncLock = new();
    string[] items = [];
    int selected;
    int anchorColumn;
    int anchorRow;

    public bool IsOpen => Read().IsOpen;

    public IReadOnlyList<string> Items => Read().Items;

    public int Selected => Read().Selected;

    public int AnchorColumn => Read().AnchorColumn;

    public int AnchorRow => Read().AnchorRow;

    /// <summary>Opens on <paramref name="items"/> with the first - the ghost's command -
    /// highlighted. An empty list stays closed.</summary>
    public void Open(IReadOnlyList<string> items, int column, int row)
    {
        lock (syncLock)
        {
            this.items = [.. items];
            selected = 0;
            anchorColumn = column;
            anchorRow = row;
        }
    }

    /// <summary>Moves the highlight, stopping at either end rather than wrapping.</summary>
    public void Move(int delta)
    {
        lock (syncLock)
        {
            if (items.Length > 0)
            {
                selected = Math.Clamp(selected + delta, 0, items.Length - 1);
            }
        }
    }

    /// <summary>Replaces the items after the typed line changed. The highlighted command
    /// stays highlighted if it is still listed; otherwise the first is. No items closes, and
    /// a closed list stays closed.</summary>
    public void Refill(IReadOnlyList<string> items)
    {
        lock (syncLock)
        {
            if (this.items.Length == 0)
            {
                return;
            }

            var current = this.items[selected];
            this.items = [.. items];
            selected = Math.Max(0, Array.IndexOf(this.items, current));
        }
    }

    public void Close()
    {
        lock (syncLock)
        {
            items = [];
            selected = 0;
        }
    }

    /// <summary>Reads the list and closes it in one step, so two callers racing - the UI
    /// thread accepting and the PTY thread closing for a new prompt - never both see it open.
    /// </summary>
    public SuggestionListSnapshot Take()
    {
        lock (syncLock)
        {
            var taken = Read();
            items = [];
            selected = 0;
            return taken;
        }
    }

    public SuggestionListSnapshot Read()
    {
        lock (syncLock)
        {
            return new SuggestionListSnapshot(
                items.Length > 0,
                items,
                selected,
                anchorColumn,
                anchorRow
            );
        }
    }
}

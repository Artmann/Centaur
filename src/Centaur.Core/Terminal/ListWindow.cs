namespace Centaur.Core.Terminal;

/// <summary>
/// Which slice of a long list a view with room for <c>capacity</c> rows shows. A list that
/// builds only that slice costs the same however many items sit behind it.
/// </summary>
public static class ListWindow
{
    /// <summary>
    /// The first row to show so that <paramref name="index"/> is on screen, moving the window
    /// as little as possible. A negative index only clamps.
    /// </summary>
    public static int Reveal(int first, int index, int total, int capacity)
    {
        if (index >= 0)
        {
            if (index < first)
            {
                first = index;
            }
            else if (index - capacity >= first)
            {
                first = index - capacity + 1;
            }
        }

        return Clamp(first, total, capacity);
    }

    /// <summary>The first row after scrolling by <paramref name="delta"/> rows.</summary>
    public static int Scroll(int first, int delta, int total, int capacity) =>
        Clamp(Clamp(first, total, capacity) + delta, total, capacity);

    // Never before the start, and never so far that rows after the end are left empty.
    static int Clamp(int first, int total, int capacity) =>
        Math.Clamp(first, 0, Math.Max(0, total - capacity));
}

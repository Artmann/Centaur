namespace Centaur.Core.Terminal;

/// <summary>Directories on both sides must already be normalized by <see cref="CommandHistory.NormalizeDirectory"/>.</summary>
public static class HistoryRanking
{
    const int everywhere = int.MaxValue;

    public static IReadOnlyList<string> Rank(
        IEnumerable<HistoryEntry> entries,
        string input,
        string? directory,
        DateTime now,
        int limit
    )
    {
        var blank = string.IsNullOrWhiteSpace(input);
        var best = new Dictionary<string, (int Group, double Score, string Command)>(
            StringComparer.OrdinalIgnoreCase
        );

        foreach (var entry in entries)
        {
            if (!matches(entry.Command, input, blank))
            {
                continue;
            }

            var group = closeness(entry.Directory, directory);
            if (blank && group == everywhere)
            {
                continue;
            }

            var score = Score(entry, now);
            if (
                !best.TryGetValue(entry.Command, out var seen)
                || group < seen.Group
                || (group == seen.Group && score > seen.Score)
            )
            {
                best[entry.Command] = (group, score, entry.Command);
            }
        }

        return top(best.Values, limit);
    }

    // Suggestions show one or a handful of rows, so keep only the best `limit` in order
    // rather than sorting every match.
    static List<string> top(
        IEnumerable<(int Group, double Score, string Command)> candidates,
        int limit
    )
    {
        var kept = new List<(int Group, double Score, string Command)>(Math.Min(limit, 64));
        if (limit <= 0)
        {
            return [];
        }

        foreach (var candidate in candidates)
        {
            if (kept.Count == limit && !ranksAbove(candidate, kept[^1]))
            {
                continue;
            }

            var at = kept.Count;
            while (at > 0 && ranksAbove(candidate, kept[at - 1]))
            {
                at--;
            }

            kept.Insert(at, candidate);
            if (kept.Count > limit)
            {
                kept.RemoveAt(kept.Count - 1);
            }
        }

        var commands = new List<string>(kept.Count);
        foreach (var candidate in kept)
        {
            commands.Add(candidate.Command);
        }

        return commands;
    }

    static bool ranksAbove(
        (int Group, double Score, string Command) a,
        (int Group, double Score, string Command) b
    ) => a.Group < b.Group || (a.Group == b.Group && a.Score > b.Score);

    /// <summary>Frequency halved every 14 days of disuse; shared by eviction and ranking.</summary>
    public static double Score(HistoryEntry entry, DateTime now)
    {
        var ageDays = Math.Max(0, (now - entry.LastUsed).TotalDays);
        return entry.Count * Math.Pow(0.5, ageDays / 14.0);
    }

    static bool matches(string command, string input, bool blank) =>
        blank
        || (
            command.Length > input.Length
            && command.StartsWith(input, StringComparison.OrdinalIgnoreCase)
        );

    // 0 is the same folder, n is the n-th ancestor of the query folder, otherwise everywhere.
    static int closeness(string? entryFolder, string? folder)
    {
        if (entryFolder == null || folder == null)
        {
            return everywhere;
        }

        if (string.Equals(entryFolder, folder, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var parent = entryFolder.AsSpan().TrimEnd('\\');
        var rest = folder.AsSpan();
        if (
            rest.Length <= parent.Length
            || rest[parent.Length] != '\\'
            || !rest.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
        )
        {
            return everywhere;
        }

        // Count the non-empty segments below the ancestor without allocating them.
        var depth = 0;
        var inSegment = false;
        foreach (var c in rest[parent.Length..])
        {
            if (c == '\\')
            {
                inSegment = false;
            }
            else if (!inSegment)
            {
                inSegment = true;
                depth++;
            }
        }

        return depth;
    }
}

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

        return best
            .Values.OrderBy(v => v.Group)
            .ThenByDescending(v => v.Score)
            .Take(limit)
            .Select(v => v.Command)
            .ToList();
    }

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

        var ancestor = entryFolder;
        if (string.Equals(ancestor, folder, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var prefix = ancestor.EndsWith('\\') ? ancestor : ancestor + "\\";
        if (!folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return everywhere;
        }

        return folder[prefix.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Length;
    }
}

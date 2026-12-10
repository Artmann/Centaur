using System.Text.Json;

namespace Centaur.Core.Terminal;

public class CommandHistory
{
    const int maxEntries = 5000;

    readonly object gate = new();
    readonly List<HistoryEntry> entries = [];
    readonly JsonFileStore<HistoryDocument> store;
    readonly string? filePath;
    readonly Action<Exception>? onError;
    readonly Func<DateTime> clock;
    bool importedPowerShellHistory;

    public CommandHistory(
        string? filePath = null,
        Action<Exception>? onError = null,
        Func<DateTime>? clock = null
    )
    {
        this.filePath = filePath;
        this.onError = onError;
        this.clock = clock ?? (() => DateTime.UtcNow);
        store = new JsonFileStore<HistoryDocument>(filePath, onError: onError);
    }

    public bool ImportedPowerShellHistory
    {
        get
        {
            lock (gate)
            {
                return importedPowerShellHistory;
            }
        }
        set
        {
            lock (gate)
            {
                importedPowerShellHistory = value;
            }
        }
    }

    public IReadOnlyList<HistoryEntry> Entries
    {
        get
        {
            lock (gate)
            {
                return entries.ToList();
            }
        }
    }

    public static string? NormalizeDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path.Trim().Replace('/', '\\'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }

        var root = Path.GetPathRoot(full);
        if (root != null && root.Length >= full.Length)
        {
            return full;
        }

        return full.TrimEnd('\\', '/');
    }

    public void Record(string command, string? directory)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        var folder = NormalizeDirectory(directory);
        var now = clock();

        lock (gate)
        {
            var index = entries.FindIndex(e => sameKey(e, command, folder));
            if (index >= 0)
            {
                var existing = entries[index];
                entries[index] = existing with
                {
                    Command = command,
                    Count = existing.Count + 1,
                    LastUsed = now,
                };
                return;
            }

            entries.Add(new HistoryEntry(command, folder, 1, now));
            if (entries.Count > maxEntries)
            {
                evictLowestScore(now);
            }
        }
    }

    public string? FindMatch(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return null;
        }

        lock (gate)
        {
            string? best = null;
            var bestTime = DateTime.MinValue;
            foreach (var entry in entries)
            {
                if (
                    entry.Command.Length > prefix.Length
                    && entry.Command.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && entry.LastUsed >= bestTime
                )
                {
                    best = entry.Command;
                    bestTime = entry.LastUsed;
                }
            }

            return best;
        }
    }

    public IReadOnlyList<string> GetAll()
    {
        lock (gate)
        {
            var newest = new Dictionary<string, (string Command, DateTime LastUsed)>(
                StringComparer.OrdinalIgnoreCase
            );
            foreach (var entry in entries)
            {
                if (
                    !newest.TryGetValue(entry.Command, out var seen)
                    || entry.LastUsed >= seen.LastUsed
                )
                {
                    newest[entry.Command] = (entry.Command, entry.LastUsed);
                }
            }

            return newest.Values.OrderBy(v => v.LastUsed).Select(v => v.Command).ToList();
        }
    }

    public void Load()
    {
        if (filePath == null || !File.Exists(filePath))
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(filePath);
            using var doc = JsonDocument.Parse(stream);
            var (loaded, imported) = parse(doc.RootElement);

            lock (gate)
            {
                entries.Clear();
                entries.AddRange(loaded);
                importedPowerShellHistory = imported;
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                entries.Clear();
                importedPowerShellHistory = false;
            }

            onError?.Invoke(ex);
        }
    }

    public void Save()
    {
        HistoryDocument document;
        lock (gate)
        {
            document = new HistoryDocument
            {
                Entries = entries.ToList(),
                ImportedPowerShellHistory = importedPowerShellHistory,
            };
        }

        store.Save(document);
    }

    (List<HistoryEntry> Entries, bool Imported) parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            var document = root.Deserialize<HistoryDocument>();
            return ([.. document?.Entries ?? []], document?.ImportedPowerShellHistory ?? false);
        }

        // The pre-folder format was a bare list of commands, oldest first.
        var commands = root.Deserialize<List<string>>() ?? [];
        var now = clock();
        var migrated = new List<HistoryEntry>();
        for (var i = 0; i < commands.Count; i++)
        {
            migrated.Add(
                new HistoryEntry(commands[i], null, 1, now.AddSeconds(i - commands.Count))
            );
        }

        return (migrated, false);
    }

    static bool sameKey(HistoryEntry entry, string command, string? folder) =>
        entry.Command.Equals(command, StringComparison.OrdinalIgnoreCase)
        && string.Equals(entry.Directory, folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Frequency halved every 14 days of disuse; shared by eviction and ranking.</summary>
    public static double Score(HistoryEntry entry, DateTime now)
    {
        var ageDays = Math.Max(0, (now - entry.LastUsed).TotalDays);
        return entry.Count * Math.Pow(0.5, ageDays / 14.0);
    }

    void evictLowestScore(DateTime now)
    {
        var victim = -1;
        var lowest = double.MaxValue;
        for (var i = 0; i < entries.Count - 1; i++)
        {
            var score = Score(entries[i], now);
            if (score < lowest)
            {
                lowest = score;
                victim = i;
            }
        }

        if (victim >= 0)
        {
            entries.RemoveAt(victim);
        }
    }
}

using System.Globalization;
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

    // Set when an unreadable file could not be copied aside: saving would then destroy the
    // only copy of the user's history, so nothing is written for the rest of the session.
    bool saveBlocked;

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

    /// <summary>True once <see cref="Load"/> found a file it could not read.</summary>
    public bool LoadFailed { get; private set; }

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
        if (!isRecordable(command))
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

    /// <summary>
    /// Seeds history from commands run elsewhere, oldest first. Each distinct command becomes
    /// one folder-less entry counted by its occurrences, dated by its last position so the
    /// order survives, and never dated earlier than an entry already there.
    /// </summary>
    public void Import(IReadOnlyList<string> commands)
    {
        var now = clock();
        commands = commands.Where(isImportable).ToList();
        var lastPosition = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < commands.Count; i++)
        {
            lastPosition[commands[i]] = i;
            counts[commands[i]] = counts.GetValueOrDefault(commands[i]) + 1;
        }

        lock (gate)
        {
            var folderless = indexFolderless();
            foreach (var (command, position) in lastPosition.OrderBy(p => p.Value))
            {
                var usedAt = now.AddSeconds(position - commands.Count);
                if (folderless.TryGetValue(command, out var index))
                {
                    var existing = entries[index];
                    entries[index] = existing with
                    {
                        Count = existing.Count + counts[command],
                        LastUsed = existing.LastUsed > usedAt ? existing.LastUsed : usedAt,
                    };
                    continue;
                }

                entries.Add(new HistoryEntry(commands[position], null, counts[command], usedAt));
                folderless[command] = entries.Count - 1;
            }

            keepHighestScoring(now);
        }
    }

    // Folder-less entries' positions by command, so a merge is one pass however long either
    // side is. Call with the gate held.
    Dictionary<string, int> indexFolderless()
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Directory == null)
            {
                index.TryAdd(entries[i].Command, i);
            }
        }

        return index;
    }

    // Drops the lowest-scoring entries past the cap in one sort, keeping the rest in order.
    void keepHighestScoring(DateTime now)
    {
        if (entries.Count <= maxEntries)
        {
            return;
        }

        var kept = Enumerable
            .Range(0, entries.Count)
            .OrderByDescending(i => HistoryRanking.Score(entries[i], now))
            .Take(maxEntries)
            .ToHashSet();
        var survivors = entries.Where((_, i) => kept.Contains(i)).ToList();
        entries.Clear();
        entries.AddRange(survivors);
    }

    public IReadOnlyList<string> Suggest(string input, string? directory, int limit)
    {
        var folder = NormalizeDirectory(directory);
        var now = clock();
        // Ranked under the lock rather than over a copy: this runs on every keystroke.
        lock (gate)
        {
            return HistoryRanking.Rank(entries, input, folder, now, limit);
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

    /// <summary>
    /// Reads the history file. A file that cannot be read is copied aside before anything can
    /// save over it, history starts empty, <see cref="LoadFailed"/> is set, and a
    /// <see cref="HistoryLoadException"/> says where the copy went.
    /// </summary>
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
                LoadFailed = true;
            }

            throw new HistoryLoadException(setAside(filePath, ex), ex);
        }
    }

    // Copies the unreadable file beside itself and returns the message for the user.
    string setAside(string path, Exception loadError)
    {
        var reason = loadError.Message.TrimEnd('.', ' ');
        var stamp = clock().ToLocalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var copy = $"{path}.unreadable-{stamp}";
        try
        {
            File.Copy(path, copy, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (gate)
            {
                saveBlocked = true;
            }

            return $"{path}: {reason}. Centaur could not keep a copy of it ({ex.Message.TrimEnd('.', ' ')}), "
                + "so it will not save history this session. Fix or delete that file, then restart Centaur.";
        }

        return $"{path}: {reason}. Centaur kept a copy at {copy} and started a new history. "
            + $"To get your old commands back, fix that copy and move it over {path} while Centaur is closed.";
    }

    public void Save()
    {
        HistoryDocument document;
        lock (gate)
        {
            if (saveBlocked)
            {
                return;
            }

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
            var usable = (document?.Entries ?? []).Where(e =>
                e != null && isRecordable(e.Command) && e.Count >= 1
            );
            return ([.. usable], document?.ImportedPowerShellHistory ?? false);
        }

        // The pre-folder format was a bare list of commands, oldest first.
        var commands = (root.Deserialize<List<string?>>() ?? [])
            .Where(isRecordable)
            .Select(c => c!)
            .ToList();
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

    // A command spanning lines would reach the shell as several Enters when accepted.
    static bool isRecordable(string? command) =>
        !string.IsNullOrWhiteSpace(command) && command.IndexOfAny(['\r', '\n']) < 0;

    // A PSReadLine continuation left open at the end of the file is half a command.
    static bool isImportable(string command) => isRecordable(command) && !command.EndsWith('`');

    static bool sameKey(HistoryEntry entry, string command, string? folder) =>
        entry.Command.Equals(command, StringComparison.OrdinalIgnoreCase)
        && string.Equals(entry.Directory, folder, StringComparison.OrdinalIgnoreCase);

    void evictLowestScore(DateTime now)
    {
        var victim = -1;
        var lowest = double.MaxValue;
        for (var i = 0; i < entries.Count - 1; i++)
        {
            var score = HistoryRanking.Score(entries[i], now);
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

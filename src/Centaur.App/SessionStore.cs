using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Centaur.Core.Diagnostics;
using Centaur.Core.Terminal;

namespace Centaur.App;

/// <summary>
/// The saved window, tabs and panes. Every save keeps the version it replaces as
/// <c>session.json.bak</c>, so a file damaged by a power cut or a bad write still has a good
/// layout one step behind it.
/// </summary>
public class SessionStore
{
    readonly JsonFileStore<SessionData> store;
    readonly string? filePath;
    readonly string? backupPath;
    readonly Func<DateTime> clock;

    static readonly JsonSerializerOptions jsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SessionData Data { get; set; } = new();

    public SessionStore(
        string? filePath = null,
        Action<Exception>? onError = null,
        Func<DateTime>? clock = null
    )
    {
        this.filePath = filePath;
        this.clock = clock ?? (() => DateTime.Now);
        backupPath = filePath == null ? null : filePath + ".bak";
        store = new JsonFileStore<SessionData>(filePath, jsonOptions, onError, backupPath);
    }

    /// <summary>
    /// Reads the saved session. When the file is there but cannot be read, it is copied aside
    /// and the backup is used instead. Returns the message to show the user when that happened,
    /// or null when there is nothing to report.
    /// </summary>
    public string? Load()
    {
        if (filePath == null || !File.Exists(filePath))
        {
            // A missing file is a fresh start, or the user deleted it to get one. The backup is
            // deliberately left alone: bringing it back would undo that.
            return null;
        }

        if (TryRead(filePath, out var data, out var problem))
        {
            Data = data;
            return null;
        }

        var copy = KeepCopy("unreadable");
        var kept = copy == null ? "" : $" A copy of it was kept at {copy}.";

        if (
            backupPath != null
            && File.Exists(backupPath)
            && TryRead(backupPath, out var backup, out _)
        )
        {
            Data = backup;
            var restored = RestoreBackupOverDamagedFile(copy);
            return $"{filePath} could not be read ({problem}), so your tabs were restored from the backup "
                + $"taken one change earlier.{kept}{restored}";
        }

        return $"{filePath} could not be read ({problem}) and there was no usable backup, so Centaur "
            + $"started with a blank tab.{kept} If you can repair that copy, move it over {filePath} "
            + "while Centaur is closed.";
    }

    /// <summary>
    /// Puts the backup back as the session file, so the damaged file is not met again on the
    /// next start and the next save cannot rotate it into the backup slot over the good copy.
    /// Only done once the damaged file is safely copied aside: without that copy, it is the
    /// user's only chance to recover anything newer than the backup.
    /// </summary>
    string RestoreBackupOverDamagedFile(string? damagedCopy)
    {
        if (damagedCopy == null || filePath == null || backupPath == null)
        {
            return "";
        }

        try
        {
            File.Copy(backupPath, filePath, overwrite: true);
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $" The backup could not be put back in place ({ex.Message.TrimEnd('.', ' ')}); "
                + $"it is still at {backupPath}, and the tabs will be saved again on the next change.";
        }
    }

    public void Save()
    {
        using (CentaurMetrics.SessionSave.Measure())
        {
            store.Save(Data);
        }
    }

    /// <summary>
    /// Copies the session file beside itself, as <c>session.json.{reason}-{time}</c>, before
    /// something is about to replace it. Returns the copy's path, or null when there was nothing
    /// to copy or the copy failed.
    /// </summary>
    public string? KeepCopy(string reason)
    {
        if (filePath == null || !File.Exists(filePath))
        {
            return null;
        }

        var stamp = clock().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var copy = $"{filePath}.{reason}-{stamp}";
        try
        {
            File.Copy(filePath, copy, overwrite: false);
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static bool TryRead(string path, out SessionData data, out string problem)
    {
        data = null!;
        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                problem = "the file is empty";
                return false;
            }

            var parsed = JsonSerializer.Deserialize<SessionData>(json, jsonOptions);
            if (parsed == null)
            {
                problem = "the file holds no session";
                return false;
            }

            parsed.Tabs ??= [];
            data = parsed;
            problem = "";
            return true;
        }
        catch (Exception ex)
            when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            problem = ex.Message.TrimEnd('.', ' ');
            return false;
        }
    }
}

namespace Centaur.Core.Terminal;

/// <summary>
/// Reads PSReadLine's history file. It holds one command per line, except that a command
/// spanning lines ends each non-final line with a backtick.
/// </summary>
public static class PowerShellHistoryImport
{
    public static IReadOnlyList<string> Parse(IEnumerable<string> lines)
    {
        var commands = new List<string>();
        string? pending = null;

        foreach (var line in lines)
        {
            var text = pending == null ? line : pending + "\n" + line;
            if (text.EndsWith('`'))
            {
                pending = text;
                continue;
            }

            pending = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                commands.Add(text);
            }
        }

        if (pending != null)
        {
            commands.Add(pending);
        }

        return commands;
    }

    public static IReadOnlyList<string> ReadFile(string path)
    {
        // PSReadLine keeps the file open while a PowerShell session is running.
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite
        );
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return Parse(lines);
    }
}

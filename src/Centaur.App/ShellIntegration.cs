using System.Text;

namespace Centaur.App;

/// <summary>
/// The PowerShell integration script and the arguments that launch a shell with it. The script
/// makes the shell report its folder (OSC 7), its prompt bounds (OSC 133) and the command that
/// actually ran (OSC 633;E), which is how a pane learns where it is without guessing from
/// typed <c>cd</c> lines.
///
/// It goes in as <c>-EncodedCommand</c> rather than a file: Windows PowerShell's default
/// <c>Restricted</c> policy blocks running a <c>.ps1</c> but not command text, so this works
/// without overriding the user's execution policy.
/// </summary>
public static class ShellIntegration
{
    static readonly string[] powerShellNames = ["powershell", "powershell.exe", "pwsh", "pwsh.exe"];

    static readonly Lazy<string> script = new(LoadScript);

    public static string Script => script.Value;

    /// <summary>
    /// The launch arguments for a shell command that is PowerShell and nothing else: the
    /// executable, optionally with a directory, optionally quoted, with no arguments of its own.
    /// Anything else gives null and starts as the user wrote it - a user who passes their own
    /// arguments has chosen how their shell starts.
    /// </summary>
    public static string[]? ArgumentsFor(string shellCommand)
    {
        var executable = BareExecutable(shellCommand.Trim());
        if (executable == null)
        {
            return null;
        }

        var name = Path.GetFileName(executable);
        if (!powerShellNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(Script));
        return ["-NoExit", "-EncodedCommand", encoded];
    }

    /// <summary>
    /// The executable path when the command is only that, or null when it carries arguments.
    /// An unquoted path may hold spaces (<c>C:\Program Files\...</c>), so a word starting with a
    /// dash is what marks an argument there.
    /// </summary>
    static string? BareExecutable(string command)
    {
        if (command.StartsWith('"'))
        {
            var close = command.IndexOf('"', 1);
            return close == command.Length - 1 ? command[1..close] : null;
        }

        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Any(w => w.StartsWith('-') || w.StartsWith('/')) ? null : command;
    }

    static string LoadScript()
    {
        using var stream =
            typeof(ShellIntegration).Assembly.GetManifestResourceStream(
                "Centaur.App.ShellIntegration.ps1"
            )
            ?? throw new InvalidOperationException(
                "The shell integration script is missing from the build."
            );
        using var reader = new StreamReader(stream);
        return Compact(reader.ReadToEnd());
    }

    // The script travels on the command line, base64 of UTF-16, so every character costs
    // nearly three. Its comments and indentation are for whoever edits it, not the shell -
    // and it holds no here-strings, the one place either would mean anything.
    static string Compact(string script) =>
        string.Join(
            '\n',
            script
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0 && !line.StartsWith('#'))
        );
}

using Centaur.Core.Hosting;
using Centaur.Core.Terminal;

namespace Centaur.App;

public class SuggestionExtension : IExtension, ISuggestionProvider
{
    readonly CommandHistory history;
    readonly INotificationService notifications;
    readonly string powerShellHistoryPath;
    IDisposable? commandSub;

    public int Priority => 100;

    public SuggestionExtension(
        CommandHistory history,
        INotificationService notifications,
        string? powerShellHistoryPath = null
    )
    {
        this.powerShellHistoryPath = powerShellHistoryPath ?? ConfigPaths.PowerShellHistoryFile();
        this.history = history;
        this.notifications = notifications;
    }

    public Task ActivateAsync(IExtensionContext context)
    {
        try
        {
            history.Load();
        }
        catch (Exception ex)
        {
            notifications.Show(
                "History Error",
                $"Could not load command history: {ex.Message}",
                NotificationSeverity.Warning
            );
        }

        importPowerShellHistory();

        commandSub = context.Events.Subscribe<CommandSubmittedEvent>(e =>
        {
            RecordCommand(e.Command, e.Directory);
        });

        return Task.CompletedTask;
    }

    void importPowerShellHistory()
    {
        if (history.ImportedPowerShellHistory)
        {
            return;
        }

        try
        {
            history.Import(PowerShellHistoryImport.ReadFile(powerShellHistoryPath));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // No PowerShell history to import is not an error.
        }
        catch (Exception ex)
        {
            notifications.Show(
                "History Error",
                $"Could not import your PowerShell history from {powerShellHistoryPath}: {ex.Message}. Suggestions will build up from the commands you run in Centaur.",
                NotificationSeverity.Warning
            );
        }

        history.ImportedPowerShellHistory = true;
        saveHistory();
    }

    public string? GetSuggestion(string currentInput)
    {
        if (string.IsNullOrWhiteSpace(currentInput))
        {
            return null;
        }

        var suggestions = history.Suggest(currentInput, null, 1);
        return suggestions.Count > 0 ? suggestions[0] : null;
    }

    public void RecordCommand(string command, string? directory)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        history.Record(command.Trim(), directory);
        saveHistory();
    }

    void saveHistory()
    {
        try
        {
            history.Save();
        }
        catch (Exception ex)
        {
            notifications.Show(
                "History Error",
                $"Could not save command history: {ex.Message}",
                NotificationSeverity.Warning
            );
        }
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        commandSub?.Dispose();
        return ValueTask.CompletedTask;
    }
}

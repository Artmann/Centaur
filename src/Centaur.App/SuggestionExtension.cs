using Centaur.Core.Diagnostics;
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
            using (CentaurMetrics.HistoryLoad.Measure())
            {
                history.Load();
            }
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

    // After a failed load the in-memory history is empty, and importing would save it over
    // the file the user may still want back.
    void importPowerShellHistory()
    {
        if (history.ImportedPowerShellHistory || history.LoadFailed)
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
                $"Could not import your PowerShell history from {powerShellHistoryPath}: {ex.Message.TrimEnd('.', ' ')}. Suggestions will build up from the commands you run in Centaur.",
                NotificationSeverity.Warning
            );
        }

        history.ImportedPowerShellHistory = true;
        saveHistory();
    }

    public IReadOnlyList<string> GetSuggestions(string input, string? directory, int limit)
    {
        using (CentaurMetrics.SuggestionQuery.Measure())
        {
            return history.Suggest(input, directory, limit);
        }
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

using Centaur.Core.Hosting;
using Centaur.Core.Terminal;

namespace Centaur.App;

public class SuggestionExtension : IExtension, ISuggestionProvider
{
    readonly CommandHistory history;
    readonly INotificationService notifications;
    IDisposable? commandSub;

    public int Priority => 100;

    public SuggestionExtension(CommandHistory history, INotificationService notifications)
    {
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

        commandSub = context.Events.Subscribe<CommandSubmittedEvent>(e =>
        {
            RecordCommand(e.Command);
        });

        return Task.CompletedTask;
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

    public void RecordCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        history.Record(command.Trim(), null);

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

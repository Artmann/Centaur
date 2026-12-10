using Centaur.Core.Hosting;

namespace Centaur.Tests;

sealed class RecordingNotifications : INotificationService
{
    public List<(string Title, string Message, NotificationSeverity Severity)> Shown { get; } = [];

    public void Show(
        string title,
        string message,
        NotificationSeverity severity = NotificationSeverity.Info
    ) => Shown.Add((title, message, severity));
}

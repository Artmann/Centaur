namespace Centaur.Core.Terminal;

/// <summary>
/// The command history file could not be read. The message is written for the user: it says
/// what went wrong, where the unreadable file was set aside, and how to get it back.
/// </summary>
public sealed class HistoryLoadException(string message, Exception inner)
    : Exception(message, inner);

using Centaur.Core.Terminal;

namespace Centaur.Core.Hosting;

public record TerminalReadyEvent;

public record TerminalShutdownEvent;

public record BufferChangedEvent;

public record BufferResizedEvent(int Columns, int Rows);

public record ThemeChangedEvent(TerminalTheme NewTheme);

public record PtyDataReceivedEvent(ReadOnlyMemory<byte> Data);

public record PtyExitedEvent(int ExitCode);

/// <summary>A command the user ran, and the folder the pane was in when it ran - not the
/// folder a <c>cd</c> moved it to. Null when the folder is not known.</summary>
public record CommandSubmittedEvent(string Command, string? Directory = null);

public record ReverseSearchRequestedEvent;

public record SettingsRequestedEvent;

/// <summary>One setting was saved, named by its <see cref="SettingIds"/> id - or the empty
/// string for a bulk save. Lets an extension follow the user's configuration without holding a
/// <see cref="Settings"/> reference of its own.</summary>
public record SettingsChangedEvent(string Id);

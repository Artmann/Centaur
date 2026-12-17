using System.Buffers;
using Avalonia.Threading;
using Centaur.Core.Diagnostics;
using Centaur.Core.Hosting;
using Centaur.Core.Pty;
using Centaur.Core.Terminal;
using Centaur.Pty.Windows;

namespace Centaur.App;

/// <summary>
/// The pane's half of the conversation with its shell: starting the child process, writing to
/// it, and tearing it down. Output goes straight back out through the callback the pane
/// supplies - this type never touches the screen buffer.
///
/// It also tracks the pane's working directory: from the shell's own reports when it is
/// integrated, and otherwise from the command lines the user submits.
/// </summary>
public sealed class ShellChannel
{
    readonly INotificationService notifications;
    readonly Settings settings;
    readonly Action<ReadOnlySequence<byte>> onOutput;

    // Raised before every user-initiated write, so the pane can jump the view back to the
    // live edge. Protocol replies (Respond) deliberately don't fire it.
    readonly Action onUserInput;

    readonly string? preferredDirectory;
    PtySession? session;
    bool started;

    public ShellChannel(
        INotificationService notifications,
        Settings settings,
        string? preferredDirectory,
        Action<ReadOnlySequence<byte>> onOutput,
        Action onUserInput
    )
    {
        this.notifications = notifications;
        this.settings = settings;
        this.preferredDirectory = preferredDirectory;
        this.onOutput = onOutput;
        this.onUserInput = onUserInput;
        WorkingDirectory = preferredDirectory;
    }

    /// <summary>Raised on the UI thread once the child process has gone away.</summary>
    public event Action? Exited;

    public event Action? WorkingDirectoryChanged;

    /// <summary>Where this pane's shell is: reported by the shell when integrated, otherwise
    /// inferred from submitted commands. Each pane keeps its own.</summary>
    public string? WorkingDirectory { get; private set; }

    /// <summary>Drops user input on the floor while leaving protocol replies working, so a
    /// pane can be parked next to a long-running command without being typed into.</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>How long this shell takes to answer a key and to have its answer drawn.
    /// The pane reports the key, the output and the frame; it records into
    /// <see cref="CentaurMetrics"/>.</summary>
    public InputLatency Latency { get; } = CentaurMetrics.NewInputLatency();

    /// <summary>True when the shell was launched with the integration script, so it is expected
    /// to report its folder. Set when <see cref="Start"/> spawns the shell.</summary>
    public bool IsIntegrationRequested { get; internal set; }

    /// <summary>True once the shell has reported its folder itself (OSC 7). From then on the
    /// reports are the truth and submitted command lines are no longer read for <c>cd</c>.</summary>
    public bool IsIntegrated { get; private set; }

    /// <summary>True once the shell is up and writes will reach it.</summary>
    public bool IsConnected => session != null;

    /// <summary>
    /// Spawns the shell at the given grid size. Idempotent: the pane calls this from its
    /// layout pass, which runs repeatedly, but only the first call starts anything.
    /// </summary>
    public async void Start(int columns, int rows)
    {
        if (started)
        {
            return;
        }
        started = true;

        // Read once, so the pane keeps talking to the shell it was started with even if the
        // setting changes underneath it. A changed shell reaches the next pane, not this one.
        var command = ResolveShellCommand();

        try
        {
            WorkingDirectory = ResolveStartingDirectory();
            var arguments = ShellIntegration.ArgumentsFor(command);
            IsIntegrationRequested = arguments != null;
            var options = new PtyOptions(
                executable: arguments != null ? QuoteIfSpaced(command.Trim()) : command,
                arguments: arguments,
                columns: columns,
                rows: rows,
                workingDirectory: WorkingDirectory
            );

            session = await SpawnAsync(options);
            WarnIfBundledHostUnavailable();
        }
        catch (Exception ex)
        {
            notifications.Show(
                "Shell",
                $"Could not start '{command}': {ex.Message.TrimEnd('.', ' ')}. "
                    + "Change it in Settings → General → Shell.",
                NotificationSeverity.Error
            );
        }
    }

    async Task<PtySession> SpawnAsync(PtyOptions options)
    {
        using (CentaurMetrics.PtySpawn.Measure())
        {
            return await PtySession.StartAsync(
                options,
                onOutput,
                () => Dispatcher.UIThread.Post(() => Exited?.Invoke())
            );
        }
    }

    void WarnIfBundledHostUnavailable()
    {
        var problem = BundledHostFallback.TakeUnreported();
        if (problem != null)
        {
            notifications.Show(
                "Shell",
                $"Centaur could not use its bundled console host ({problem}), so typing and "
                    + "history recall reach the screen about 16 ms later. Reinstalling Centaur "
                    + "restores it.",
                NotificationSeverity.Warning
            );
        }
    }

    public void Resize(int columns, int rows)
    {
        session?.Resize(columns, rows);
    }

    public async void Stop()
    {
        var stopping = session;
        session = null;
        if (stopping != null)
        {
            await stopping.DisposeAsync();
        }
    }

    /// <summary>Sends user input, unless the pane is read-only.</summary>
    public void Send(byte[] data)
    {
        if (IsReadOnly)
        {
            return;
        }

        onUserInput();
        Write(data, "Input Error");
    }

    /// <summary>
    /// Writes a mouse report. Read-only silences it like user input - a pane parked beside a
    /// running command should not be clickable either - but unlike <see cref="Send"/> it leaves
    /// the view where it is: under button-event tracking every drag pixel comes through here,
    /// and yanking the pane to the live edge on each one would make scrollback unusable.
    /// </summary>
    public void SendMouse(byte[] data)
    {
        if (IsReadOnly)
        {
            return;
        }

        Write(data, "Input Error");
    }

    /// <summary>
    /// Writes a parser-generated protocol reply (Device Attributes, DECRQM, OSC color or
    /// clipboard). Unlike <see cref="Send"/> this ignores the read-only gate and does not
    /// move the view: these are answers to the program's own questions, not user input, and
    /// a program that never gets them stalls on its startup timeouts before it will echo.
    /// Called from the PTY read thread, but it writes to the input pipe, so nothing contends.
    /// </summary>
    public void Respond(byte[] data) => Write(data, "Terminal Error");

    // The one place bytes reach the pty. Fire-and-forget: nothing upstream awaits a keystroke,
    // and a failed write is reported rather than thrown into a void.
    async void Write(byte[] data, string errorTitle)
    {
        var target = session;
        if (target == null)
        {
            return;
        }

        try
        {
            using (CentaurMetrics.PtyWrite.Measure())
            {
                await target.WriteAsync(data);
            }
        }
        catch (Exception ex)
        {
            notifications.Show(errorTitle, ex.Message, NotificationSeverity.Error);
        }
    }

    /// <summary>
    /// The shell said where it is (OSC 7). Call on the UI thread. Every prompt reports the
    /// folder, so staying put is not a change and does not touch the settings file.
    /// </summary>
    public void NoteReportedDirectory(string path)
    {
        IsIntegrated = true;
        if (string.Equals(WorkingDirectory, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        MoveTo(path);
    }

    /// <summary>
    /// Without integration the shell never tells us where it is, so we read each submitted
    /// command line and follow directory changes ourselves, relative to this pane's folder.
    /// See <see cref="WorkingDirectoryTracker"/>. An integrated shell reports instead.
    /// </summary>
    public void NoteCommandSubmitted(string command)
    {
        if (IsIntegrated)
        {
            return;
        }

        // Not settings.LastFolder: that is whichever pane moved last, not this one.
        var target = WorkingDirectoryTracker.Resolve(command, WorkingDirectory);
        if (target == null)
        {
            return;
        }

        MoveTo(target);
    }

    void MoveTo(string path)
    {
        settings.UpdateLastFolder(path);
        WorkingDirectory = path;
        WorkingDirectoryChanged?.Invoke();
    }

    /// <summary>The configured shell, falling back to the default when the setting has been
    /// emptied - an empty command line would fail to spawn with a less obvious message.</summary>
    string ResolveShellCommand() =>
        string.IsNullOrWhiteSpace(settings.ShellCommand)
            ? Settings.DefaultShellCommand
            : settings.ShellCommand;

    /// <summary>A bare path with spaces is ambiguous once arguments follow it on the command
    /// line, so it is quoted; an already quoted one is left alone.</summary>
    static string QuoteIfSpaced(string executable) =>
        executable.Contains(' ') && !executable.StartsWith('"') ? $"\"{executable}\"" : executable;

    string? ResolveStartingDirectory()
    {
        var directory = preferredDirectory ?? settings.GetStartingDirectory();
        if (directory == null || Directory.Exists(directory))
        {
            return directory;
        }

        notifications.Show(
            "Starting Directory",
            $"Directory \"{directory}\" not found. Using default instead.",
            NotificationSeverity.Warning
        );
        return null;
    }
}

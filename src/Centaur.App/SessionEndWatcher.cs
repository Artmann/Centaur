using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Centaur.App;

/// <summary>
/// Tells the session when Windows is about to shut down, restart or sign out, while the shells
/// are still alive. Without it the first sign of a shutdown is the shells dying.
/// </summary>
/// <remarks>
/// <para>Windows asks every top-level window <c>WM_QUERYENDSESSION</c> before it ends the
/// session, then confirms or cancels with <c>WM_ENDSESSION</c>. The watcher hooks the main
/// window's own message loop to hear both: Avalonia handles the query on a hidden window of its
/// own, which is not the one the session belongs to. Neither message is marked handled, so
/// Avalonia's answer to Windows is unchanged.</para>
/// <para><see cref="AskToShutDownBeforeChildren"/> is the other half. Processes are shut down
/// in descending order of their shutdown level, and the shells start at the default level - the
/// same as Centaur's unless Centaur raises its own.</para>
/// </remarks>
sealed class SessionEndWatcher : IDisposable
{
    const uint wmQueryEndSession = 0x0011;
    const uint wmEndSession = 0x0016;

    // Top of the range Windows sets aside for applications that must shut down first.
    const uint firstShutdownLevel = 0x3FF;

    readonly Window window;
    readonly Win32Properties.CustomWndProcHookCallback hook;
    readonly Action ending;
    readonly Action cancelled;

    SessionEndWatcher(Window window, Action ending, Action cancelled)
    {
        this.window = window;
        this.ending = ending;
        this.cancelled = cancelled;
        hook = OnMessage;
        Win32Properties.AddWndProcHookCallback(window, hook);
    }

    /// <summary>Starts listening on <paramref name="window"/>. Returns null off Windows, where
    /// there is no session end to hear.</summary>
    public static SessionEndWatcher? Attach(Window window, Action ending, Action cancelled) =>
        OperatingSystem.IsWindows() ? new SessionEndWatcher(window, ending, cancelled) : null;

    /// <summary>
    /// Has Windows end Centaur before the shells it started, so a shutdown reaches the window
    /// while every pane is still open. Returns false if Windows refused, which leaves the
    /// shell-exit grace period in <see cref="SessionAutosave"/> as the only protection.
    /// </summary>
    public static bool AskToShutDownBeforeChildren() =>
        !OperatingSystem.IsWindows() || SetProcessShutdownParameters(firstShutdownLevel, 0);

    IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == wmQueryEndSession)
        {
            ending();
        }
        else if (message == wmEndSession)
        {
            // wParam is TRUE when the session really is ending, FALSE when the shutdown was
            // cancelled after all.
            if (wParam == IntPtr.Zero)
            {
                cancelled();
            }
            else
            {
                ending();
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose() => Win32Properties.RemoveWndProcHookCallback(window, hook);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetProcessShutdownParameters(uint dwLevel, uint dwFlags);
}

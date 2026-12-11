using System.Diagnostics;
using System.Runtime.InteropServices;
using Centaur.App;

namespace Centaur.Tests;

/// <summary>
/// A real Centaur process for end-to-end tests: the built <c>Centaur.App.exe</c>, started with
/// a config directory of its own so it never reads or writes the user's session, and with
/// <c>cmd.exe</c> as its shell so each pane is one cheap child process the test can find and
/// kill.
/// </summary>
/// <remarks>
/// Only processes this harness started - the app and that app's own children - are ever
/// signalled. Never stop Centaur by name: that would take the user's terminal with it.
/// </remarks>
sealed class RunningCentaur : IDisposable
{
    static readonly TimeSpan startTimeout = TimeSpan.FromSeconds(30);

    readonly Process process;

    RunningCentaur(Process process)
    {
        this.process = process;
    }

    public int ProcessId => process.Id;

    public bool HasExited => process.HasExited;

    /// <summary>Writes the settings a test instance runs with into <paramref name="configDir"/>.</summary>
    public static void PrepareConfig(string configDir)
    {
        Directory.CreateDirectory(configDir);
        File.WriteAllText(
            Path.Combine(configDir, "settings.json"),
            """{ "ShellCommand": "cmd.exe" }"""
        );
    }

    /// <summary>Starts Centaur and waits until <paramref name="expectedShells"/> panes have a
    /// shell running, which is how a test knows the saved layout has been restored.</summary>
    public static async Task<RunningCentaur> StartAsync(string configDir, int expectedShells)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Centaur.App.exe");
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = configDir,
        };
        info.Environment["CENTAUR_CONFIG_DIR"] = configDir;
        info.Environment["CENTAUR_PSREADLINE_HISTORY"] = Path.Combine(configDir, "no-history.txt");

        var app = new RunningCentaur(Process.Start(info)!);
        try
        {
            await app.WaitForShellsAsync(expectedShells);
            await app.WaitForWindowAsync();
        }
        catch
        {
            app.Dispose();
            throw;
        }
        return app;
    }

    /// <summary>The <c>cmd.exe</c> processes this instance started, one per pane.</summary>
    public IReadOnlyList<int> Shells() => ChildProcesses.Of(process.Id, "cmd.exe");

    public async Task WaitForShellsAsync(int count)
    {
        await WaitUntilAsync(
            () => Shells().Count == count,
            startTimeout,
            () => $"expected {count} shells, saw {Shells().Count}"
        );

        // Settle: a pane whose shell started may still be wiring itself up.
        await Task.Delay(500);
    }

    async Task WaitForWindowAsync()
    {
        await WaitUntilAsync(
            () =>
            {
                process.Refresh();
                return process.MainWindowHandle != IntPtr.Zero;
            },
            startTimeout,
            () => "the window never appeared"
        );
    }

    /// <summary>
    /// Kills the shells one at a time, the way a Windows shutdown does when it reaches them
    /// before Centaur, until the last pane has gone and taken the window with it. A tab in the
    /// background starts its shell only once the tab in front has closed, so that one is killed
    /// too when it appears.
    /// </summary>
    /// <remarks>
    /// The pause between kills matters. Shutdown ends processes over seconds, so each lost pane
    /// has time to reach a debounced save. Killing them all inside one debounce window would let
    /// the window close before any save ran, and a test written that way passes against code
    /// that loses everything on a real restart.
    /// </remarks>
    public async Task KillShellsUntilTheWindowClosesAsync(TimeSpan pause)
    {
        var clock = Stopwatch.StartNew();
        while (!process.HasExited)
        {
            if (clock.Elapsed > startTimeout)
            {
                throw new TimeoutException("Centaur did not close after its shells were killed");
            }

            var shells = Shells();
            if (shells.Count == 0)
            {
                await Task.Delay(100);
                continue;
            }

            KillProcess(shells[0]);
            await Task.Delay(pause);
        }

        AssertExitedCleanly();
    }

    public void KillOneShell() => KillProcess(Shells()[0]);

    /// <summary>What Windows sends every top-level window before a shutdown or restart.</summary>
    public void SendQueryEndSession()
    {
        process.Refresh();
        SendMessageTimeout(
            process.MainWindowHandle,
            0x0011,
            IntPtr.Zero,
            IntPtr.Zero,
            0,
            5000,
            out _
        );
    }

    /// <summary>Moves and resizes the window, as a user dragging it would.</summary>
    public void MoveWindow(int x, int y, int width, int height)
    {
        process.Refresh();
        SetWindowPos(process.MainWindowHandle, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010);
    }

    /// <summary>Asks the window to close, as the close button does.</summary>
    public async Task CloseAsync()
    {
        process.CloseMainWindow();
        await WaitForExitAsync();
        AssertExitedCleanly();
    }

    /// <summary>A crash on the way out can happen after the session was saved, so the saved
    /// file alone would never show it.</summary>
    void AssertExitedCleanly()
    {
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Centaur exited with code 0x{process.ExitCode:X8} instead of closing cleanly; "
                    + "the Application event log has its stack"
            );
        }
    }

    /// <summary>Ends the process without warning: a crash, or a power cut.</summary>
    public async Task CrashAsync()
    {
        process.Kill(entireProcessTree: true);
        await WaitForExitAsync();
    }

    public async Task WaitForExitAsync()
    {
        using var timeout = new CancellationTokenSource(startTimeout);
        await process.WaitForExitAsync(timeout.Token);
    }

    public void Dispose()
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(10_000);
        }
        process.Dispose();
    }

    public static async Task WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        Func<string> describeFailure
    )
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > timeout)
            {
                throw new TimeoutException(describeFailure());
            }
            await Task.Delay(100);
        }
    }

    static void KillProcess(int pid)
    {
        try
        {
            using var shell = Process.GetProcessById(pid);
            shell.Kill();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    /// <summary>Reads the session the instance in <paramref name="configDir"/> saved.</summary>
    public static SessionData ReadSession(string configDir)
    {
        var store = new SessionStore(Path.Combine(configDir, "session.json"));
        store.Load();
        return store.Data;
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result
    );

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr insertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags
    );
}

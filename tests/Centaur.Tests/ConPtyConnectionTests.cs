using System.Text;
using Centaur.Core.Pty;
using Centaur.Pty.Windows;
using Xunit;

namespace Centaur.Tests;

public class ConPtyConnectionTests
{
    [Fact]
    public async Task CreateAsync_SpawnsPowerShell()
    {
        var options = new PtyOptions(executable: "powershell.exe", columns: 80, rows: 24);

        await using var pty = await ConPtyConnection.CreateAsync(options);

        Assert.True(pty.ProcessId > 0);
    }

    [Fact]
    public async Task CreateAsync_ReceivesInitialOutput()
    {
        var options = new PtyOptions(executable: "cmd.exe", columns: 80, rows: 24);
        await using var pty = await ConPtyConnection.CreateAsync(options);

        // Wait a moment for initial output
        await Task.Delay(500);

        // Try to read any available output
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var output = new StringBuilder();

        try
        {
            var result = await pty.Output.ReadAsync(cts.Token);
            if (result.Buffer.Length > 0)
            {
                output.Append(Encoding.UTF8.GetString(result.Buffer));
                pty.Output.AdvanceTo(result.Buffer.End);
            }
        }
        catch (OperationCanceledException) { }

        // Should receive at least some output (VT sequences from ConPTY)
        Assert.True(output.Length > 0, "Expected to receive some initial output from PTY");
    }

    /// <summary>
    /// The test host's own stdout is a redirected pipe. Unless the child is told to take its
    /// std handles from the pseudo console, it inherits that pipe instead and its output never
    /// reaches the terminal - the same happens to Centaur started with redirected output.
    /// </summary>
    [Fact]
    public async Task CreateAsync_ChildWritesToThePseudoConsole_NotOurStdout()
    {
        var options = new PtyOptions(
            executable: "cmd.exe",
            arguments:
            [
                "/c",
                "echo",
                "centaur-marker",
                "&",
                "ping",
                "-n",
                "3",
                "127.0.0.1",
                ">nul",
            ],
            columns: 80,
            rows: 24
        );
        await using var pty = await ConPtyConnection.CreateAsync(options);

        var output = new StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            while (!output.ToString().Contains("centaur-marker", StringComparison.Ordinal))
            {
                var result = await pty.Output.ReadAsync(cts.Token);
                output.Append(Encoding.UTF8.GetString(result.Buffer));
                pty.Output.AdvanceTo(result.Buffer.End);
                if (result.IsCompleted)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }

        Assert.Contains("centaur-marker", output.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// conhost keeps the output pipe open after the shell exits, so the pipe alone never says the
    /// shell is gone. Without completing the output the pane outlives its shell forever. Whatever
    /// the shell printed last must still arrive before the output completes.
    /// </summary>
    [Fact]
    public async Task Output_CompletesAfterTheShellExits_WithItsLastOutputDelivered()
    {
        var options = new PtyOptions(
            executable: "cmd.exe",
            arguments: ["/c", "echo", "centaur-last-words"],
            columns: 80,
            rows: 24
        );
        await using var pty = await ConPtyConnection.CreateAsync(options);

        var output = new StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var completed = false;
        try
        {
            while (!completed)
            {
                var result = await pty.Output.ReadAsync(cts.Token);
                output.Append(Encoding.UTF8.GetString(result.Buffer));
                pty.Output.AdvanceTo(result.Buffer.End);
                completed = result.IsCompleted;
            }
        }
        catch (OperationCanceledException) { }

        Assert.True(completed, "output never completed after the shell exited");
        Assert.Contains("centaur-last-words", output.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The output is read with a blocking read that only returns when the shell prints. Closing
    /// a pane whose shell sits silently at its prompt must still interrupt it, or the close hangs.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_WhileTheShellIsSilent_ReturnsPromptly()
    {
        var options = new PtyOptions(executable: "cmd.exe", columns: 80, rows: 24);
        var pty = await ConPtyConnection.CreateAsync(options);
        await Task.Delay(500);

        var dispose = pty.DisposeAsync().AsTask();

        // Throws TimeoutException, failing the test, if the close hangs.
        await dispose.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Closing a pseudo console in the moments after its shell starts - a pane closed as soon
    /// as it opened - left both the shell and its console host running for good, on Windows'
    /// conhost as well as the bundled one. Closing a pane must end the shell it started.
    /// </summary>
    [Fact]
    public async Task DisposeAsync_RightAfterStart_EndsTheShell()
    {
        var shells = new List<System.Diagnostics.Process>();
        for (var i = 0; i < 4; i++)
        {
            var options = new PtyOptions(executable: "cmd.exe", columns: 80, rows: 24);
            var pty = await ConPtyConnection.CreateAsync(options);
            shells.Add(System.Diagnostics.Process.GetProcessById(pty.ProcessId));
            await pty.DisposeAsync();
        }

        foreach (var shell in shells)
        {
            using (shell)
            {
                Assert.True(shell.WaitForExit(5000), $"shell {shell.Id} outlived its pane");
            }
        }
    }

    /// <summary>A typed character's echo is read as soon as the shell writes it, not on the
    /// next tick of a polling loop. The timer tick alone is ~15.6ms, so a median well under it
    /// means nothing is sleeping between the shell's write and our read.</summary>
    [Fact]
    public async Task Output_DeliversAnEchoWithoutWaitingForAPollTick()
    {
        var options = new PtyOptions(
            executable: "cmd.exe",
            arguments: ["/q", "/k", "prompt $G"],
            columns: 80,
            rows: 24
        );
        await using var pty = await ConPtyConnection.CreateAsync(options);
        await ReadUntil(pty, ">", TimeSpan.FromSeconds(10));

        var samples = new List<double>();
        for (var i = 0; i < 15; i++)
        {
            await Task.Delay(60);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            await pty.Input.WriteAsync("x"u8.ToArray());
            await pty.Input.FlushAsync();
            await ReadUntil(pty, "x", TimeSpan.FromSeconds(5));
            samples.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        samples.Sort();
        var median = samples[samples.Count / 2];
        Assert.True(median < 8, $"median echo took {median:F1}ms");
    }

    static async Task ReadUntil(ConPtyConnection pty, string expected, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var seen = new StringBuilder();
        while (!seen.ToString().Contains(expected, StringComparison.Ordinal))
        {
            var result = await pty.Output.ReadAsync(cts.Token);
            seen.Append(Encoding.UTF8.GetString(result.Buffer));
            pty.Output.AdvanceTo(result.Buffer.End);
        }
    }

    [Fact]
    public async Task Input_CanWriteData()
    {
        var options = new PtyOptions(executable: "cmd.exe", columns: 80, rows: 24);
        await using var pty = await ConPtyConnection.CreateAsync(options);

        // Writing should not throw
        await pty.Input.WriteAsync("test\r"u8.ToArray());
        await pty.Input.FlushAsync();

        Assert.True(true);
    }

    [Fact]
    public async Task Resize_DoesNotThrow()
    {
        var options = new PtyOptions(executable: "cmd.exe", columns: 80, rows: 24);
        await using var pty = await ConPtyConnection.CreateAsync(options);

        // Should not throw
        pty.Resize(120, 40);

        Assert.True(true);
    }

    [Fact]
    public async Task CreateAsync_WithMissingExecutable_Throws()
    {
        var options = new PtyOptions(
            executable: "centaur-no-such-program.exe",
            columns: 80,
            rows: 24
        );

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ConPtyConnection.CreateAsync(options)
        );

        Assert.Contains("CreateProcess failed", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAsync_WithMissingWorkingDirectory_Throws()
    {
        var options = new PtyOptions(
            executable: "cmd.exe",
            columns: 80,
            rows: 24,
            workingDirectory: Path.Combine(Path.GetTempPath(), "centaur-no-such-directory")
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ConPtyConnection.CreateAsync(options)
        );
    }

    /// <summary>A failed startup must release everything it opened. Each leaked pseudo console
    /// keeps handles (and an OpenConsole process) alive, so the count would climb per attempt.</summary>
    [Fact]
    public async Task CreateAsync_WhenProcessCreationFails_LeaksNoHandles()
    {
        const int attempts = 40;
        var options = new PtyOptions(
            executable: "centaur-no-such-program.exe",
            columns: 80,
            rows: 24
        );

        // Warm up first: the first few attempts pull in pages, threads and JIT state.
        await FailToCreate(options, 5);
        var before = CurrentHandleCount();

        await FailToCreate(options, attempts);
        var after = CurrentHandleCount();

        Assert.True(
            after - before < attempts,
            $"handle count grew from {before} to {after} over {attempts} failed startups"
        );
    }

    static async Task FailToCreate(PtyOptions options, int attempts)
    {
        for (var i = 0; i < attempts; i++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ConPtyConnection.CreateAsync(options)
            );
        }

        // Handles owned by the discarded connections are released by their finalizers.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    /// <summary>
    /// Windows' own conhost sends a screen update only on its 60 Hz render tick, so every
    /// redraw - an echoed key, a history recall - reached us about 16 ms late. The OpenConsole
    /// shipped beside the app sends it as soon as it is written. conpty.dll quietly falls back to
    /// the system conhost when OpenConsole.exe is not beside it, so the test looks for the
    /// process itself rather than trusting that the DLL loaded.
    /// </summary>
    [Fact]
    public async Task CreateAsync_HostsTheShellInTheBundledOpenConsole()
    {
        var options = new PtyOptions(executable: "cmd.exe", columns: 80, rows: 24);
        await using var pty = await ConPtyConnection.CreateAsync(options);

        var bundled = Path.Combine(AppContext.BaseDirectory, "OpenConsole.exe");
        var hosts = System
            .Diagnostics.Process.GetProcessesByName("OpenConsole")
            .Where(p => string.Equals(ImagePath(p), bundled, StringComparison.OrdinalIgnoreCase));

        Assert.True(pty.UsesBundledConsoleHost);
        Assert.NotEmpty(hosts);
    }

    static string? ImagePath(System.Diagnostics.Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Another user's or an elevated OpenConsole; not ours either way.
            return null;
        }
    }

    static int CurrentHandleCount()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        self.Refresh();
        return self.HandleCount;
    }
}

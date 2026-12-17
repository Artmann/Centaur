using System.IO.Pipelines;
using Centaur.Core.Pty;
using Microsoft.Win32.SafeHandles;

namespace Centaur.Pty.Windows;

public class ConPtyConnection : IPtyConnection
{
    /// <summary>How long the output must stay quiet after the shell exits before it is
    /// considered drained.</summary>
    static readonly TimeSpan exitDrainQuiet = TimeSpan.FromMilliseconds(200);

    readonly Pipe outputPipe = new();
    readonly Pipe inputPipe = new();

    // Set by the reader thread when it finishes, however it finishes.
    readonly TaskCompletionSource readerDone = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    readonly TaskCompletionSource processExited = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    PseudoConsole? console;
    CancellationTokenSource? cts;
    Task? inputPumpTask;
    Task? exitDrainTask;
    RegisteredWaitHandle? exitRegistration;
    ProcessWaitHandle? exitWaitHandle;

    // The reader thread's own handle, opened by that thread, so a blocked read can be cancelled.
    IntPtr readerThread;
    volatile bool stopReading;
    long lastOutputTicks;

    public PipeReader Output => outputPipe.Reader;
    public PipeWriter Input => inputPipe.Writer;
    public int ProcessId => console?.ProcessId ?? 0;

    /// <summary>True when the shell runs in the OpenConsole shipped with the app rather than
    /// Windows' own conhost, whose 60 Hz render tick delays every screen update.</summary>
    public bool UsesBundledConsoleHost => console?.UsesBundledHost ?? false;

    ConPtyConnection() { }

    public static async Task<ConPtyConnection> CreateAsync(PtyOptions options)
    {
        var connection = new ConPtyConnection();
        await Task.Run(() => connection.Initialize(options));
        return connection;
    }

    void Initialize(PtyOptions options)
    {
        console = PseudoConsole.Start(options);
        cts = new CancellationTokenSource();

        using (var started = new ManualResetEventSlim())
        {
            var reader = new Thread(() => ReadOutput(started))
            {
                IsBackground = true,
                Name = "pty-output",
            };
            reader.Start();
            started.Wait();
        }

        inputPumpTask = Task.Run(() => InputPumpAsync(cts.Token));

        // The process handle is signalled on exit; the pool waits on it without a thread.
        exitWaitHandle = new ProcessWaitHandle(console.ProcessHandle);
        exitRegistration = ThreadPool.RegisterWaitForSingleObject(
            exitWaitHandle,
            (_, _) => processExited.TrySetResult(),
            null,
            Timeout.Infinite,
            executeOnlyOnce: true
        );
        exitDrainTask = StopReadingOnceDrainedAsync(cts.Token);
    }

    /// <summary>
    /// The read loop, on a thread of its own. ReadFile blocks until the shell writes, so output
    /// is picked up the moment it exists, rather than on the next tick of a timer that Windows
    /// rounds up to ~15.6ms - which every echoed keystroke used to wait for.
    /// </summary>
    void ReadOutput(ManualResetEventSlim started)
    {
        readerThread = NativeMethods.OpenThread(
            NativeMethods.ThreadTerminate,
            false,
            NativeMethods.GetCurrentThreadId()
        );
        started.Set();

        var buffer = new byte[4096];
        try
        {
            while (!stopReading)
            {
                var read = console!.ReadOutput(buffer);
                if (read < 0 || stopReading)
                {
                    break;
                }

                Volatile.Write(ref lastOutputTicks, Environment.TickCount64);
                outputPipe
                    .Writer.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, read), cts!.Token)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
            }
        }
        catch (OperationCanceledException) { }
        catch { }
        finally
        {
            outputPipe.Writer.Complete();
            readerDone.TrySetResult();
        }
    }

    /// <summary>
    /// conhost holds the output pipe open after the shell exits, so the read never sees the
    /// end. Once the shell is gone, conhost gets a moment to flush what it last rendered; when
    /// the output has then been quiet for <see cref="exitDrainQuiet"/>, it is finished.
    /// </summary>
    async Task StopReadingOnceDrainedAsync(CancellationToken ct)
    {
        try
        {
            await processExited.Task.WaitAsync(ct);
            var exitedAt = Environment.TickCount64;
            var quietMs = (long)exitDrainQuiet.TotalMilliseconds;
            while (true)
            {
                var since = Math.Max(exitedAt, Volatile.Read(ref lastOutputTicks));
                var remaining = quietMs - (Environment.TickCount64 - since);
                if (remaining <= 0)
                {
                    break;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(remaining), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposal stops the reader itself.
            return;
        }

        await StopReadingAsync();
    }

    /// <summary>Ends the read loop. A read blocked on a silent shell is cancelled; the loop
    /// may be between reads when that lands, so it is repeated until the thread is out.</summary>
    async Task StopReadingAsync()
    {
        stopReading = true;
        while (!readerDone.Task.IsCompleted)
        {
            NativeMethods.CancelSynchronousIo(readerThread);
            try
            {
                await readerDone.Task.WaitAsync(TimeSpan.FromMilliseconds(20));
            }
            catch (TimeoutException)
            {
                // Still blocked: the cancel landed between reads, so send another.
            }
        }
    }

    async Task InputPumpAsync(CancellationToken ct)
    {
        if (console == null)
        {
            return;
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await inputPipe.Reader.ReadAsync(ct);
                console.WriteInput(result.Buffer);
                inputPipe.Reader.AdvanceTo(result.Buffer.End);

                if (result.IsCompleted)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        finally
        {
            await inputPipe.Reader.CompleteAsync();
        }
    }

    public void Resize(int columns, int rows) => console?.Resize(columns, rows);

    public async Task WaitForExitAsync(CancellationToken ct = default)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            ct,
            cts?.Token ?? CancellationToken.None
        );
        try
        {
            await processExited.Task.WaitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        cts?.Cancel();

        if (readerThread != IntPtr.Zero)
        {
            await StopReadingAsync();
        }

        foreach (var task in new[] { inputPumpTask, exitDrainTask })
        {
            if (task == null)
            {
                continue;
            }

            try
            {
                await task;
            }
            catch { }
        }

        exitRegistration?.Unregister(null);
        exitWaitHandle?.Dispose();

        await outputPipe.Reader.CompleteAsync();
        await outputPipe.Writer.CompleteAsync();
        await inputPipe.Reader.CompleteAsync();
        await inputPipe.Writer.CompleteAsync();

        console?.Dispose();
        cts?.Dispose();

        if (readerThread != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(readerThread);
            readerThread = IntPtr.Zero;
        }
    }

    /// <summary>Lets the thread pool wait on the shell's process handle, which it does not own.</summary>
    sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeFileHandle process)
        {
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
        }
    }
}

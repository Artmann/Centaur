using System.Buffers;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using Centaur.Core.Pty;
using Centaur.Pty.Windows;

namespace Centaur.Benchmarks;

/// <summary>
/// Keystroke-to-echo through a real ConPTY: one character written to cmd.exe's input and the
/// time until its echo is read back out of the output pipe, then erased again. This is the
/// part of typing latency the pane's read loop is responsible for; it excludes the frame.
/// </summary>
[SimpleJob(RunStrategy.Monitoring, iterationCount: 40, invocationCount: 1, warmupCount: 5)]
public class EchoLatencyBenchmarks
{
    ConPtyConnection pty = null!;

    [GlobalSetup]
    public void Setup()
    {
        pty = ConPtyConnection
            .CreateAsync(
                new PtyOptions(executable: "cmd.exe", arguments: ["/q", "/k", "prompt $G"])
            )
            .GetAwaiter()
            .GetResult();
        WaitFor(">", TimeSpan.FromSeconds(10));
    }

    [GlobalCleanup]
    public void Cleanup() => pty.DisposeAsync().AsTask().GetAwaiter().GetResult();

    [Benchmark]
    public void TypeOneCharacter()
    {
        Write("x");
        WaitFor("x", TimeSpan.FromSeconds(5));
    }

    // Erases the character outside the timed region, so each iteration starts on a quiet pipe.
    [IterationCleanup]
    public void Erase()
    {
        Write("\b");
        Drain(TimeSpan.FromMilliseconds(60));
    }

    void Write(string text)
    {
        pty.Input.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask().GetAwaiter().GetResult();
        pty.Input.FlushAsync().AsTask().GetAwaiter().GetResult();
    }

    void WaitFor(string expected, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var seen = new StringBuilder();
        while (true)
        {
            var result = pty.Output.ReadAsync(cts.Token).AsTask().GetAwaiter().GetResult();
            seen.Append(Encoding.UTF8.GetString(result.Buffer.ToArray()));
            pty.Output.AdvanceTo(result.Buffer.End);
            if (seen.ToString().Contains(expected, StringComparison.Ordinal))
            {
                return;
            }
        }
    }

    void Drain(TimeSpan quiet)
    {
        while (true)
        {
            using var cts = new CancellationTokenSource(quiet);
            try
            {
                var result = pty.Output.ReadAsync(cts.Token).AsTask().GetAwaiter().GetResult();
                pty.Output.AdvanceTo(result.Buffer.End);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Centaur.Core.Diagnostics;

/// <summary>
/// Every metric Centaur measures. Adding one is one line here and one <c>Record</c> or
/// <c>Add</c> where it happens: <see cref="MetricsRecorder"/> picks up any instrument on this
/// meter, and the log, the report and <c>dotnet-counters monitor --counters Centaur</c> all
/// see it without further wiring.
///
/// Nothing leaves the machine. Recording with no listener attached costs a flag check, so
/// instruments can sit on hot paths.
///
/// Names are <c>centaur.&lt;area&gt;.&lt;what&gt;</c>; durations are milliseconds.
/// </summary>
public static class CentaurMetrics
{
    public const string MeterName = "Centaur";

    public static readonly Meter Meter = new(MeterName);

    /// <summary>A key sent to the shell until the shell's first output after it, tagged with
    /// the kind of key. The delay the user feels before anything moves.</summary>
    public static readonly Histogram<double> InputEcho = Meter.CreateHistogram<double>(
        "centaur.input.echo",
        "ms",
        "Key sent to the shell's first output after it"
    );

    /// <summary>A key sent until the first frame drawn after the shell answered it.</summary>
    public static readonly Histogram<double> InputFrame = Meter.CreateHistogram<double>(
        "centaur.input.frame",
        "ms",
        "Key sent to the first frame drawn after the shell answered"
    );

    public static readonly Histogram<double> PtyWrite = Meter.CreateHistogram<double>(
        "centaur.pty.write",
        "ms",
        "Writing input to the shell's pipe"
    );

    public static readonly Histogram<double> PtySpawn = Meter.CreateHistogram<double>(
        "centaur.pty.spawn",
        "ms",
        "Starting a pane's shell"
    );

    public static readonly Histogram<double> OutputParse = Meter.CreateHistogram<double>(
        "centaur.output.parse",
        "ms",
        "Parsing one chunk of shell output into the screen"
    );

    public static readonly Histogram<long> OutputChunk = Meter.CreateHistogram<long>(
        "centaur.output.chunk",
        "By",
        "Size of one chunk of shell output"
    );

    public static readonly Histogram<double> RenderFrame = Meter.CreateHistogram<double>(
        "centaur.render.frame",
        "ms",
        "Drawing one pane's frame"
    );

    public static readonly Histogram<double> SuggestionQuery = Meter.CreateHistogram<double>(
        "centaur.suggestions.query",
        "ms",
        "Looking up history suggestions for the line being typed"
    );

    public static readonly Histogram<double> HistoryLoad = Meter.CreateHistogram<double>(
        "centaur.history.load",
        "ms",
        "Loading the command history at startup"
    );

    public static readonly Histogram<double> SessionSave = Meter.CreateHistogram<double>(
        "centaur.session.save",
        "ms",
        "Writing session.json"
    );

    /// <summary>A pane's key-to-echo and key-to-frame timer, recording into this meter.</summary>
    public static InputLatency NewInputLatency() => new(InputEcho, InputFrame);
}

/// <summary>Times a block into a histogram, in milliseconds:
/// <c>using var _ = CentaurMetrics.SessionSave.Measure();</c></summary>
public static class HistogramTiming
{
    public static Timing Measure(this Histogram<double> histogram) =>
        new(histogram, Stopwatch.GetTimestamp());

    public readonly struct Timing(Histogram<double> histogram, long start) : IDisposable
    {
        public void Dispose() =>
            histogram.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
}

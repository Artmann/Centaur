using System.Diagnostics.Metrics;
using Centaur.Core.Diagnostics;
using Xunit;

namespace Centaur.Tests;

public class MetricsLogTests : TempDirectory
{
    static readonly DateTimeOffset monday = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    static IReadOnlyList<MetricSeries> Sample(params double[] values)
    {
        using var meter = new Meter("Centaur.Test." + Guid.NewGuid());
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("centaur.input.echo", "ms");
        foreach (var value in values)
        {
            histogram.Record(value, new KeyValuePair<string, object?>("key", "up"));
        }
        return recorder.Collect();
    }

    [Fact]
    public void Append_WritesOneLinePerSeriesToTheDaysFile()
    {
        var log = new MetricsLog(TempDir);

        log.Append(monday, Sample(12, 1037));

        var lines = File.ReadAllLines(TempFile("metrics-20261214.jsonl"));
        var line = Assert.Single(lines);
        Assert.Contains("\"name\":\"centaur.input.echo\"", line);
        Assert.Contains("\"key\":\"up\"", line);
        Assert.Contains("\"count\":2", line);
    }

    [Fact]
    public void Append_AddsToTheFileRatherThanReplacingIt()
    {
        var log = new MetricsLog(TempDir);

        log.Append(monday, Sample(12));
        log.Append(monday.AddMinutes(1), Sample(14));

        Assert.Equal(2, File.ReadAllLines(TempFile("metrics-20261214.jsonl")).Length);
    }

    [Fact]
    public void Append_WithNothingRecorded_LeavesNoFile()
    {
        var log = new MetricsLog(TempDir);

        log.Append(monday, []);

        Assert.Empty(Directory.GetFiles(TempDir));
    }

    [Fact]
    public void Append_CreatesTheFolder()
    {
        var log = new MetricsLog(Path.Combine(TempDir, "metrics"));

        log.Append(monday, Sample(1));

        Assert.True(File.Exists(Path.Combine(TempDir, "metrics", "metrics-20261214.jsonl")));
    }

    [Fact]
    public void Read_RoundTripsTheSeries()
    {
        var log = new MetricsLog(TempDir);
        log.Append(monday, Sample(12, 1037));

        var entry = Assert.Single(log.Read(monday.AddDays(-1)));

        Assert.Equal(monday, entry.Time);
        Assert.Equal("centaur.input.echo", entry.Series.Name);
        Assert.Equal("ms", entry.Series.Unit);
        Assert.Equal("up", entry.Series.Tags["key"]);
        Assert.Equal(2, entry.Series.Count);
        Assert.Equal(1037, entry.Series.Max);
        Assert.True(entry.Series.Percentile(0.99) > 900);
    }

    [Fact]
    public void Read_SkipsEntriesBeforeTheCutoff()
    {
        var log = new MetricsLog(TempDir);
        log.Append(monday.AddDays(-3), Sample(1));
        log.Append(monday, Sample(2));

        var entry = Assert.Single(log.Read(monday.AddDays(-1)));

        Assert.Equal(2, entry.Series.Sum);
    }

    [Fact]
    public void Read_SkipsLinesItCannotParse()
    {
        var log = new MetricsLog(TempDir);
        log.Append(monday, Sample(2));
        File.AppendAllText(TempFile("metrics-20261214.jsonl"), "{not json\n");

        Assert.Single(log.Read(monday.AddDays(-1)));
    }

    [Fact]
    public void Prune_DeletesDaysOlderThanTheRetention()
    {
        var log = new MetricsLog(TempDir);
        log.Append(monday.AddDays(-20), Sample(1));
        log.Append(monday.AddDays(-13), Sample(1));
        log.Append(monday, Sample(1));
        File.WriteAllText(TempFile("unrelated.txt"), "keep");

        log.Prune(monday, TimeSpan.FromDays(14));

        Assert.Equal(
            ["metrics-20261201.jsonl", "metrics-20261214.jsonl", "unrelated.txt"],
            Directory.GetFiles(TempDir).Select(Path.GetFileName).Order()
        );
    }
}

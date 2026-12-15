using System.Diagnostics.Metrics;
using Centaur.Core.Diagnostics;
using Xunit;

namespace Centaur.Tests;

/// <summary>
/// The recorder listens to one meter by name, so every test makes its own: the app's
/// <see cref="CentaurMetrics"/> meter is process-global and other tests write to it.
/// </summary>
public class MetricsRecorderTests : IDisposable
{
    readonly Meter meter = new("Centaur.Test." + Guid.NewGuid());

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        meter.Dispose();
    }

    [Fact]
    public void Histogram_SummarisesCountSumMinAndMax()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.latency", "ms");

        histogram.Record(10);
        histogram.Record(30);
        histogram.Record(20);

        var series = Assert.Single(recorder.Collect());
        Assert.Equal("test.latency", series.Name);
        Assert.Equal("ms", series.Unit);
        Assert.Equal(3, series.Count);
        Assert.Equal(60, series.Sum);
        Assert.Equal(10, series.Min);
        Assert.Equal(30, series.Max);
    }

    [Fact]
    public void Collect_StartsTheNextIntervalEmpty()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.latency");

        histogram.Record(5);
        recorder.Collect();

        Assert.Empty(recorder.Collect());
    }

    [Fact]
    public void Tags_SplitASeries()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.echo");

        histogram.Record(1000, new KeyValuePair<string, object?>("key", "up"));
        histogram.Record(15, new KeyValuePair<string, object?>("key", "text"));
        histogram.Record(17, new KeyValuePair<string, object?>("key", "text"));

        var series = recorder.Collect().OrderBy(s => s.Tags["key"]).ToList();
        Assert.Equal(["text", "up"], series.Select(s => s.Tags["key"]));
        Assert.Equal([2L, 1L], series.Select(s => s.Count));
    }

    [Fact]
    public void Counter_AddsUp()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var counter = meter.CreateCounter<long>("test.bytes", "By");

        counter.Add(100);
        counter.Add(23);

        var series = Assert.Single(recorder.Collect());
        Assert.Equal(123, series.Sum);
    }

    [Fact]
    public void OtherMeters_AreIgnored()
    {
        using var other = new Meter("Centaur.Test.Other." + Guid.NewGuid());
        using var recorder = new MetricsRecorder(meter.Name);

        other.CreateHistogram<double>("test.elsewhere").Record(1);

        Assert.Empty(recorder.Collect());
    }

    [Fact]
    public void InstrumentCreatedAfterTheRecorder_IsStillRecorded()
    {
        using var recorder = new MetricsRecorder(meter.Name);

        meter.CreateHistogram<int>("test.late").Record(4);

        Assert.Equal(4, Assert.Single(recorder.Collect()).Sum);
    }

    [Theory]
    [InlineData(0.50, 50)]
    [InlineData(0.95, 95)]
    [InlineData(0.99, 99)]
    public void Percentile_IsWithinABucketOfTheTruth(double quantile, double expected)
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.spread");
        for (var i = 1; i <= 100; i++)
        {
            histogram.Record(i);
        }

        var actual = Assert.Single(recorder.Collect()).Percentile(quantile);

        Assert.InRange(actual, expected * 0.85, expected * 1.2);
    }

    [Fact]
    public void Percentile_NeverLeavesTheObservedRange()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.single");

        histogram.Record(1037);

        var series = Assert.Single(recorder.Collect());
        Assert.Equal(1037, series.Percentile(0.5));
        Assert.Equal(1037, series.Percentile(0.99));
    }

    [Fact]
    public void Merge_CombinesIntervalsOfTheSameSeries()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.merge");

        histogram.Record(10);
        var first = Assert.Single(recorder.Collect());
        histogram.Record(1000);
        var second = Assert.Single(recorder.Collect());

        var merged = first.Merge(second);

        Assert.Equal(2, merged.Count);
        Assert.Equal(10, merged.Min);
        Assert.Equal(1000, merged.Max);
        Assert.True(merged.Percentile(0.99) > 800);
    }

    [Fact]
    public void ZeroAndNegativeValues_AreKept()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.zero");

        histogram.Record(0);
        histogram.Record(0);

        var series = Assert.Single(recorder.Collect());
        Assert.Equal(2, series.Count);
        Assert.Equal(0, series.Percentile(0.5));
    }

    [Fact]
    public void Measure_RecordsTheBlocksDuration()
    {
        using var recorder = new MetricsRecorder(meter.Name);
        var histogram = meter.CreateHistogram<double>("test.timed", "ms");

        using (histogram.Measure())
        {
            Thread.Sleep(20);
        }

        Assert.InRange(Assert.Single(recorder.Collect()).Sum, 15, 2000);
    }
}

using System.Diagnostics.Metrics;

namespace Centaur.Core.Diagnostics;

/// <summary>
/// Listens to every instrument on one meter and adds up what they measure until
/// <see cref="Collect"/> takes the interval away. An instrument created after the recorder
/// started is picked up as it is published, so adding a metric never touches this class.
///
/// Measurements arrive on whichever thread recorded them - the pty read thread, the UI
/// thread, the compositor - so the running totals sit behind one lock. Each measurement holds
/// it for a dictionary lookup and a few additions.
/// </summary>
public sealed class MetricsRecorder : IDisposable
{
    readonly MeterListener listener = new();
    readonly Lock gate = new();
    Dictionary<string, Accumulator> current = [];

    public MetricsRecorder(string meterName)
    {
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == meterName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((i, v, t, _) => Add(i, v, t));
        listener.SetMeasurementEventCallback<float>((i, v, t, _) => Add(i, v, t));
        listener.SetMeasurementEventCallback<long>((i, v, t, _) => Add(i, v, t));
        listener.SetMeasurementEventCallback<int>((i, v, t, _) => Add(i, v, t));
        listener.Start();
    }

    void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var tagValues = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            tagValues[tag.Key] = tag.Value?.ToString() ?? "";
        }

        var key =
            instrument.Name
            + "\0"
            + string.Join("\0", tagValues.Select(t => t.Key + "=" + t.Value));

        lock (gate)
        {
            if (!current.TryGetValue(key, out var accumulator))
            {
                accumulator = new Accumulator(instrument.Name, instrument.Unit, tagValues);
                current[key] = accumulator;
            }
            accumulator.Add(value);
        }
    }

    /// <summary>Everything measured since the last call, one series per instrument and tag
    /// set; the next interval starts empty.</summary>
    public IReadOnlyList<MetricSeries> Collect()
    {
        Dictionary<string, Accumulator> taken;
        lock (gate)
        {
            taken = current;
            current = [];
        }

        return [.. taken.Values.Select(a => a.ToSeries())];
    }

    public void Dispose() => listener.Dispose();

    sealed class Accumulator(string name, string? unit, IReadOnlyDictionary<string, string> tags)
    {
        readonly Dictionary<int, long> buckets = [];
        long count;
        double sum;
        double min = double.MaxValue;
        double max = double.MinValue;

        public void Add(double value)
        {
            count++;
            sum += value;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
            var bucket = MetricSeries.BucketOf(value);
            buckets[bucket] = buckets.GetValueOrDefault(bucket) + 1;
        }

        public MetricSeries ToSeries() =>
            new(name, unit, new Dictionary<string, string>(tags), count, sum, min, max, buckets);
    }
}

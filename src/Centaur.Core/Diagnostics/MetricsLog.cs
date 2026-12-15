using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Centaur.Core.Diagnostics;

/// <summary>One interval of one series, as it was written.</summary>
public sealed record MetricsEntry(DateTimeOffset Time, MetricSeries Series);

/// <summary>
/// The metrics folder: one JSON Lines file a day, <c>metrics-yyyyMMdd.jsonl</c>, each line
/// one series over one interval. Append-only, so a crash loses at most the interval in
/// memory, and plain text, so the files are as easy to read with a script as with
/// <see cref="Read"/>.
///
/// Every line carries its buckets as well as the percentiles they give, which is what lets
/// a week of one-minute intervals be merged into one honest p99.
/// </summary>
public sealed class MetricsLog(string directory)
{
    const string prefix = "metrics-";
    const string extension = ".jsonl";
    const string dateFormat = "yyyyMMdd";

    public string Directory => directory;

    string FileFor(DateTimeOffset time) =>
        Path.Combine(
            directory,
            prefix + time.ToString(dateFormat, CultureInfo.InvariantCulture) + extension
        );

    public void Append(DateTimeOffset time, IReadOnlyList<MetricSeries> series)
    {
        if (series.Count == 0)
        {
            return;
        }

        var text = new StringBuilder();
        foreach (var one in series)
        {
            text.Append(Serialize(time, one)).Append('\n');
        }

        System.IO.Directory.CreateDirectory(directory);
        File.AppendAllText(FileFor(time), text.ToString());
    }

    /// <summary>Every entry written at or after <paramref name="since"/>, oldest file first.
    /// A line that does not parse - cut short by a crash, edited by hand - is skipped.</summary>
    public IEnumerable<MetricsEntry> Read(DateTimeOffset since)
    {
        foreach (var (date, path) in Files().OrderBy(f => f.Date))
        {
            if (date < since.Date)
            {
                continue;
            }

            foreach (var line in File.ReadLines(path))
            {
                var entry = TryParse(line);
                if (entry != null && entry.Time >= since)
                {
                    yield return entry;
                }
            }
        }
    }

    /// <summary>Deletes the days that ended more than <paramref name="retention"/> before
    /// <paramref name="now"/>. Nothing else in the folder is touched.</summary>
    public void Prune(DateTimeOffset now, TimeSpan retention)
    {
        var cutoff = now.Date - retention;
        foreach (var (date, path) in Files())
        {
            if (date < cutoff)
            {
                File.Delete(path);
            }
        }
    }

    IEnumerable<(DateTime Date, string Path)> Files()
    {
        if (!System.IO.Directory.Exists(directory))
        {
            yield break;
        }

        foreach (
            var path in System.IO.Directory.EnumerateFiles(directory, prefix + "*" + extension)
        )
        {
            var stem = Path.GetFileNameWithoutExtension(path)[prefix.Length..];
            if (
                DateTime.TryParseExact(
                    stem,
                    dateFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date
                )
            )
            {
                yield return (date, path);
            }
        }
    }

    static string Serialize(DateTimeOffset time, MetricSeries series)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("time", time);
            json.WriteString("name", series.Name);
            if (series.Unit != null)
            {
                json.WriteString("unit", series.Unit);
            }
            json.WriteStartObject("tags");
            foreach (var (key, value) in series.Tags)
            {
                json.WriteString(key, value);
            }
            json.WriteEndObject();
            json.WriteNumber("count", series.Count);
            json.WriteNumber("sum", Round(series.Sum));
            json.WriteNumber("min", Round(series.Min));
            json.WriteNumber("max", Round(series.Max));
            json.WriteNumber("p50", Round(series.Percentile(0.50)));
            json.WriteNumber("p95", Round(series.Percentile(0.95)));
            json.WriteNumber("p99", Round(series.Percentile(0.99)));
            json.WriteStartObject("buckets");
            foreach (var (bucket, count) in series.Buckets.OrderBy(b => b.Key))
            {
                json.WriteNumber(bucket.ToString(CultureInfo.InvariantCulture), count);
            }
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static double Round(double value) => Math.Round(value, 3);

    static MetricsEntry? TryParse(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var tags = root.GetProperty("tags")
                .EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
            var buckets = root.GetProperty("buckets")
                .EnumerateObject()
                .ToDictionary(
                    p => int.Parse(p.Name, CultureInfo.InvariantCulture),
                    p => p.Value.GetInt64()
                );
            var series = new MetricSeries(
                root.GetProperty("name").GetString() ?? "",
                root.TryGetProperty("unit", out var unit) ? unit.GetString() : null,
                tags,
                root.GetProperty("count").GetInt64(),
                root.GetProperty("sum").GetDouble(),
                root.GetProperty("min").GetDouble(),
                root.GetProperty("max").GetDouble(),
                buckets
            );
            return new MetricsEntry(root.GetProperty("time").GetDateTimeOffset(), series);
        }
        catch (Exception ex)
            when (ex
                    is JsonException
                        or KeyNotFoundException
                        or InvalidOperationException
                        or FormatException
            )
        {
            // A torn or hand-edited line costs that line, not the whole report.
            return null;
        }
    }
}

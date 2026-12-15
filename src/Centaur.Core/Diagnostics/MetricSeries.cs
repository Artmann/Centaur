namespace Centaur.Core.Diagnostics;

/// <summary>
/// One instrument's measurements over an interval, split by its tags: the count, the sum and
/// the extremes exactly, and the distribution as log-scale buckets so percentiles survive
/// being merged across intervals, panes and days.
/// </summary>
public sealed record MetricSeries(
    string Name,
    string? Unit,
    IReadOnlyDictionary<string, string> Tags,
    long Count,
    double Sum,
    double Min,
    double Max,
    IReadOnlyDictionary<int, long> Buckets
)
{
    // Each bucket is 2^(1/4) wider than the last, so a percentile read from one is at most
    // about 19% above the truth - plenty to tell 15 ms from 1,000 ms - and a value anywhere
    // from a microsecond to an hour needs well under a hundred of them.
    const double bucketsPerDoubling = 4;

    /// <summary>The bucket zero and anything below it fall into.</summary>
    public const int ZeroBucket = int.MinValue;

    public static int BucketOf(double value) =>
        value <= 0 ? ZeroBucket : (int)Math.Ceiling(Math.Log2(value) * bucketsPerDoubling);

    static double UpperBound(int bucket) =>
        bucket == ZeroBucket ? 0 : Math.Pow(2, bucket / bucketsPerDoubling);

    /// <summary>The value <paramref name="quantile"/> of the measurements fall at or below,
    /// read from the buckets and kept inside the range actually observed.</summary>
    public double Percentile(double quantile)
    {
        if (Count == 0)
        {
            return 0;
        }

        var rank = Math.Max(1, (long)Math.Ceiling(quantile * Count));
        long seen = 0;
        foreach (var bucket in Buckets.OrderBy(b => b.Key))
        {
            seen += bucket.Value;
            if (seen >= rank)
            {
                return Math.Clamp(UpperBound(bucket.Key), Min, Max);
            }
        }

        return Max;
    }

    /// <summary>Both intervals as one. The series must be the same name and tags.</summary>
    public MetricSeries Merge(MetricSeries other)
    {
        var buckets = new Dictionary<int, long>(Buckets);
        foreach (var (bucket, count) in other.Buckets)
        {
            buckets[bucket] = buckets.GetValueOrDefault(bucket) + count;
        }

        return this with
        {
            Count = Count + other.Count,
            Sum = Sum + other.Sum,
            Min = Math.Min(Min, other.Min),
            Max = Math.Max(Max, other.Max),
            Buckets = buckets,
        };
    }
}

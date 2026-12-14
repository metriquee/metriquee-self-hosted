namespace Metriquee.Shared.Rollups;

/// <summary>
///     Log-scale latency buckets for rollups: bucket 0 holds durations under 0.1 ms, bucket k (k ≥ 1) holds
///     [0.1 ms × 1.15^(k-1), 0.1 ms × 1.15^k). Each bucket is 15 % wide, so a percentile read back from
///     merged buckets is within about 7 % of the exact value, at any scale and however many rollups are
///     merged. Durations past the last bucket (about 30 minutes) count in the last one.
/// </summary>
public static class LatencyHistogram
{
    public const int Buckets = 120;
    private const double First = 0.1;
    private const double Growth = 1.15;

    public static int Index(double ms)
    {
        if (!(ms >= First)) return 0; // also NaN
        var index = (int)Math.Floor(Math.Log(ms / First) / Math.Log(Growth)) + 1;
        return Math.Min(index, Buckets - 1);
    }

    /// <summary>A representative duration for a bucket: its geometric middle (0.05 ms for bucket 0).</summary>
    public static double Value(int index)
    {
        if (index <= 0) return First / 2;
        var low = First * Math.Pow(Growth, index - 1);
        return Math.Round(low * Math.Sqrt(Growth), 1);
    }

    /// <summary>The q-quantile (0..1) of merged bucket counts; null when there are no counts.</summary>
    public static double? Percentile(IReadOnlyDictionary<int, long> counts, double q)
    {
        var total = counts.Values.Sum();
        if (total == 0) return null;
        var rank = Math.Max(1, (long)Math.Ceiling(q * total));
        long seen = 0;
        foreach (var (index, count) in counts.OrderBy(c => c.Key))
        {
            seen += count;
            if (seen >= rank) return Value(index);
        }

        return Value(counts.Keys.Max());
    }
}

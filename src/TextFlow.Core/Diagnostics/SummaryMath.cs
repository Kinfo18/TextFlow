namespace TextFlow.Core.Diagnostics;

/// <summary>Counting and percentiles shared by the day summaries.</summary>
internal static class SummaryMath
{
    public static Dictionary<TKey, int> CountBy<T, TKey>(IEnumerable<T> items, Func<T, TKey> key)
        where TKey : notnull =>
        items.GroupBy(key).ToDictionary(g => g.Key, g => g.Count());

    public static double? Median(double[] sorted) => sorted.Length switch
    {
        0 => null,
        _ when sorted.Length % 2 == 1 => sorted[sorted.Length / 2],
        _ => (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2,
    };

    /// <summary>Nearest-rank percentile.</summary>
    public static double? Percentile(double[] sorted, double fraction) =>
        sorted.Length == 0 ? null : sorted[Math.Max(0, (int)Math.Ceiling(fraction * sorted.Length) - 1)];
}

using System.Globalization;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>The measured runs of one benchmark (SPEC.md §7.23): the p95 is the nearest-rank percentile.</summary>
internal sealed class Timings
{
    private readonly List<TimeSpan> sorted;

    public Timings(IReadOnlyList<TimeSpan> runs)
    {
        if (runs.Count == 0)
        {
            throw new ArgumentException("At least one run is needed.", nameof(runs));
        }

        sorted = [.. runs.Order()];
    }

    /// <summary>Calls <paramref name="run"/> for the warm-up runs, whose times are dropped, then for the timed runs.</summary>
    public static async Task<Timings> MeasureAsync(int warmUpRuns, int timedRuns, Func<Task<TimeSpan>> run)
    {
        for (var i = 0; i < warmUpRuns; i++)
        {
            await run();
        }

        var runs = new List<TimeSpan>();
        for (var i = 0; i < timedRuns; i++)
        {
            runs.Add(await run());
        }

        return new Timings(runs);
    }

    /// <summary>The nearest-rank 95th percentile: the run at rank ⌈0.95·n⌉ from the fastest.</summary>
    public TimeSpan P95 => sorted[(int)Math.Ceiling(0.95 * sorted.Count) - 1];

    /// <summary>The median; the mean of the two middle runs when the count is even.</summary>
    public TimeSpan Median =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;

    /// <summary>The slowest run.</summary>
    public TimeSpan Max => sorted[^1];

    /// <summary>One line for the log: count, median, p95 and max in whole milliseconds.</summary>
    public string Summary => string.Create(
        CultureInfo.InvariantCulture, $"{sorted.Count} runs: median {Ms(Median)} ms, p95 {Ms(P95)} ms, max {Ms(Max)} ms");

    private static long Ms(TimeSpan time) => (long)Math.Round(time.TotalMilliseconds, MidpointRounding.AwayFromZero);
}

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>The p95 of the benchmark (SPEC.md §7.23): nearest rank, so for 20 runs it is the 19th fastest.</summary>
public sealed class TimingsTests
{
    [Fact]
    public void P95_Of20Runs_IsThe19thFastest()
    {
        var runs = Enumerable.Range(1, 20).Reverse().Select(ms => TimeSpan.FromMilliseconds(ms)).ToList();

        Assert.Equal(TimeSpan.FromMilliseconds(19), new Timings(runs).P95);
    }

    [Fact]
    public void P95_OfOneRun_IsThatRun()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(7), new Timings([TimeSpan.FromMilliseconds(7)]).P95);
    }

    [Fact]
    public void Summary_NamesTheCountMedianP95AndMax_InWholeMilliseconds()
    {
        var timings = new Timings([.. Enumerable.Range(1, 20).Select(ms => TimeSpan.FromMilliseconds(ms * 10))]);

        Assert.Equal("20 runs: median 105 ms, p95 190 ms, max 200 ms", timings.Summary);
    }
}

using Tenet.Agent.Corrections.NoiseFilters;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary>
/// <c>SizeFilter</c>: a hunk larger than <c>learning.max_correction_lines</c>; its size is the larger of its two sides
/// (SPEC.md §7.2; DECISIONS P2-28).
/// </summary>
public sealed class SizeFilterTests
{
    private readonly SizeFilter filter = new(maxCorrectionLines: 3);

    [Fact]
    public void FR04_AnOversizedHunk_IsDropped()
    {
        var hunk = Hunks.Of(Lines(1), Lines(4));

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_AHunkAtTheLimit_IsKept()
    {
        var hunk = Hunks.Of(Lines(3), Lines(3));

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void ALargeDeletion_IsDropped_BecauseTheAiSideCounts()
    {
        var hunk = Hunks.Of(Lines(4), []);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void BothSidesAtTheLimit_AreNotAddedTogether()
    {
        var hunk = Hunks.Of(Lines(3), Lines(2));

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void ALimitBelowOne_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SizeFilter(maxCorrectionLines: 0));
    }

    private static string[] Lines(int count) => [.. Enumerable.Range(1, count).Select(i => $"line{i}();")];
}

using Tenet.Checks.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Git;

namespace Tenet.Checks.Tests.HitFilters;

// SPEC.md §7.8 step 3: with changed lines, only hits on them are kept; without (`--all`), every hit is kept.
public sealed class ChangedLinesFilterTests
{
    private static readonly ChangedLines Lines = ChangedLines.FromDiff(
        [new DiffHunk("src/a.ts", 10, 2)], ["src/a.ts", "src/b.ts"], [new GitIndexEntry("src/a.ts", false), new GitIndexEntry("src/b.ts", false)]);

    private readonly ChangedLinesFilter filter = new();

    [Fact]
    public void FR10_APreExistingHitOnAnUntouchedLine_IsDropped()
    {
        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 3), new Hit("no-db", "src/b.ts", 10)], new HitFilterContext("/repo", Lines));

        Assert.Empty(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Empty(outcome.Notices);
    }

    [Fact]
    public void FR10_AHitOnAChangedLine_IsKept()
    {
        var outcome = filter.Filter(
            [new Hit("no-db", "src/a.ts", 11), new Hit("no-db", "src/a.ts", 3), new Hit("no-x", "src/a.ts", 10)], new HitFilterContext("/repo", Lines));

        Assert.Equal([new Hit("no-db", "src/a.ts", 11), new Hit("no-x", "src/a.ts", 10)], outcome.Kept);
    }

    [Fact]
    public void FR10_WithoutChangedLines_EveryHitIsKept()
    {
        Hit[] hits = [new Hit("no-db", "src/a.ts", 3), new Hit("no-db", "src/b.ts", 10)];

        var outcome = filter.Filter(hits, new HitFilterContext("/repo", null));

        Assert.Equal(hits, outcome.Kept);
    }
}

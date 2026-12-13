using Tenet.Checks.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Checks.Tests.HitFilters;

// SPEC.md §7.8 step 3 (R-PAT-6): each filter gets the hits the one before it kept; suppressed hits and notices add up.
public sealed class HitFilterChainTests
{
    private static readonly HitFilterContext Context = new("/repo", null);

    [Fact]
    public void EachFilter_GetsTheHitsTheOneBeforeKept_AndTheOutcomesAddUp()
    {
        var first = new Scripted(drop: "a", suppress: null, notice: "first");
        var second = new Scripted(drop: null, suppress: "b", notice: "second");
        var chain = new HitFilterChain([first, second]);

        var outcome = chain.Filter([Hit("a"), Hit("b"), Hit("c")], Context);

        Assert.Equal([Hit("b"), Hit("c")], second.Seen);
        Assert.Equal([Hit("c")], outcome.Kept);
        Assert.Equal(Hit("b"), Assert.Single(outcome.Suppressed).Hit);
        Assert.Equal(["first", "second"], outcome.Notices.Select(n => n.Message));
    }

    [Fact]
    public void AnEmptyChain_KeepsEveryHit()
    {
        var outcome = new HitFilterChain([]).Filter([Hit("a")], Context);

        Assert.Equal([Hit("a")], outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Empty(outcome.Notices);
    }

    [Fact]
    public void Filters_AreTheOnesGiven_InOrder()
    {
        IHitFilter first = new Scripted(null, null, "1");
        IHitFilter second = new Scripted(null, null, "2");

        Assert.Equal([first, second], new HitFilterChain([first, second]).Filters);
    }

    private static Hit Hit(string rule) => new(rule, "src/a.ts", 1);

    private sealed class Scripted(string? drop, string? suppress, string notice) : IHitFilter
    {
        private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

        public List<Hit> Seen { get; } = [];

        public HitFilterOutcome Filter(IReadOnlyList<Hit> hits, HitFilterContext context)
        {
            Seen.AddRange(hits);
            return new HitFilterOutcome(
                [.. hits.Where(h => h.RuleId != drop && h.RuleId != suppress)],
                [.. hits.Where(h => h.RuleId == suppress).Select(h => new SuppressedHit(h, Redactor.Redact("why")))],
                [new HitFilterNotice("src/a.ts", 0, notice)]);
        }
    }
}

using Tenet.Agent.Review;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using static Tenet.Agent.Tests.Review.ReviewFakes;

namespace Tenet.Agent.Tests.Review;

// SPEC.md §7.7 "Examples" and "learned_from"; DECISIONS P3-9 (e), (f), (n).
public sealed class CandidateExamplesTests
{
    // A learned candidate's examples are its cluster's corrections, oldest first: each before invalid, each non-null after valid.
    [Fact]
    public void FR09_ALearnedCandidatesExamples_AreItsCorrections_InClusterOrder()
    {
        var examples = CandidateExamples.Of(Learned(), [Silent(S1, Sha1, "b1", "a1"), Chat(S2, "b2", null), Silent(S1, Sha2, "b3", "a3")]);

        Assert.Equal(["b1", "b2", "b3"], examples.Invalid);
        Assert.Equal(["a1", "a3"], examples.Valid);
    }

    // A words or imported candidate's examples are its stored examples, by kind, in their stored order.
    [Fact]
    public void FR09_AWordsCandidatesExamples_AreItsStoredExamples()
    {
        var candidate = Words(
            new CandidateExample(CandidateExampleKind.Valid, "v1", CandidateExampleSource.Developer),
            new CandidateExample(CandidateExampleKind.Invalid, "i1", CandidateExampleSource.Llm),
            new CandidateExample(CandidateExampleKind.Invalid, "i2", CandidateExampleSource.Developer));

        var examples = CandidateExamples.Of(candidate, []);

        Assert.Equal(["i1", "i2"], examples.Invalid);
        Assert.Equal(["v1"], examples.Valid);
    }

    // An example over 64 KiB of UTF-8 is dropped (before the first 100 are taken); exactly 64 KiB is kept.
    [Fact]
    public void FR18_AnExampleOver64KiB_IsDropped()
    {
        var exact = new string('x', CandidateExamples.MaxExampleBytes);
        var over = new string('é', (CandidateExamples.MaxExampleBytes / 2) + 1);

        var examples = CandidateExamples.Of(Learned(), [Silent(S1, Sha1, over, exact), Silent(S1, Sha1, "small", over)]);

        Assert.Equal(["small"], examples.Invalid);
        Assert.Equal([exact], examples.Valid);
    }

    // The first 100 of each kind are kept.
    [Fact]
    public void FR18_TheFirst100OfEachKind_AreKept()
    {
        var corrections = Enumerable.Range(0, 130).Select(index => Silent(S1, Sha1, "b" + index, "a" + index)).ToList();

        var examples = CandidateExamples.Of(Learned(), corrections);

        Assert.Equal(Enumerable.Range(0, 100).Select(index => "b" + index), examples.Invalid);
        Assert.Equal(Enumerable.Range(0, 100).Select(index => "a" + index), examples.Valid);
    }

    // One silent_git entry with the distinct commits in order, then one chat entry per distinct session.
    [Fact]
    public void FR09_LearnedFrom_IsOneSilentGitEntry_ThenOneChatEntryPerSession()
    {
        var origins = LearnedFrom.Of(
            Learned(),
            [Silent(S1, Sha2, "b", "a"), Chat(S2, "b", null), Silent(S1, Sha1, "b", "a"), Silent(S2, Sha2, "b", "a"), Chat(S1, "b", null), Chat(S2, "b", null)],
            "Ann");

        Assert.Equal<RuleOrigin>([new SilentGitOrigin([Sha2, Sha1]), new ChatOrigin(S2), new ChatOrigin(S1)], origins, OriginComparer.Instance);
    }

    // No silent correction: no silent_git entry.
    [Fact]
    public void FR09_LearnedFrom_HasNoSilentGitEntry_WithoutASilentCorrection()
    {
        Assert.Equal<RuleOrigin>([new ChatOrigin(S1)], LearnedFrom.Of(Learned(), [Chat(S1, "b", null)], "Ann"), OriginComparer.Instance);
    }

    // The first 100 commits, and at most 100 entries in all.
    [Fact]
    public void FR09_LearnedFrom_KeepsTheFirst100Commits_AndAtMost100Entries()
    {
        var shas = Enumerable.Range(0, 120).Select(index => index.ToString("x40", System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var sessions = Enumerable.Range(0, 150).Select(index => "0b9d6c2e-" + index.ToString("x4", System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var corrections = shas.Select(sha => Silent(S1, sha, "b", "a")).Concat(sessions.Select(session => Chat(session, "b", null))).ToList();

        var origins = LearnedFrom.Of(Learned(), corrections, "Ann");

        Assert.Equal(100, origins.Count);
        Assert.Equal(shas.Take(100), ((SilentGitOrigin)origins[0]).Commits);
        Assert.Equal(sessions.Take(99), origins.Skip(1).Select(origin => ((ChatOrigin)origin).Session));
    }

    // A rule from words is {kind: words, by: <user.name>}; an imported one names its pack and source rule.
    [Fact]
    public void FR09_LearnedFrom_OfAWordsOrImportedCandidate()
    {
        var imported = Learned() with { Origin = RuleCandidateOrigin.Imported, ClusterId = null, SourcePack = "team-pack", SourceRule = "no-db" };

        Assert.Equal<RuleOrigin>([new WordsOrigin("Ann")], LearnedFrom.Of(Words(), [], "Ann"), OriginComparer.Instance);
        Assert.Equal<RuleOrigin>([new ImportedOrigin("team-pack", "no-db")], LearnedFrom.Of(imported, [], "Ann"), OriginComparer.Instance);
    }

    private sealed class OriginComparer : IEqualityComparer<RuleOrigin>
    {
        public static OriginComparer Instance { get; } = new();

        public bool Equals(RuleOrigin? x, RuleOrigin? y) => (x, y) switch
        {
            (SilentGitOrigin a, SilentGitOrigin b) => a.Commits.SequenceEqual(b.Commits),
            _ => Equals((object?)x, y),
        };

        public int GetHashCode(RuleOrigin obj) => obj.Kind.GetHashCode(StringComparison.Ordinal);
    }
}

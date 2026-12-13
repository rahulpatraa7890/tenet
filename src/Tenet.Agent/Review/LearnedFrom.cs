using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Agent.Review;

/// <summary>
/// The <c>learned_from</c> list of an approved rule (SPEC.md §5.3, §7.7; DECISIONS P3-9 (f)). A learned rule: one
/// <c>silent_git</c> entry with the distinct commits of its silent corrections in order (the first 100), then one
/// <c>chat</c> entry per distinct session of its chat corrections, at most 100 entries in all. A rule from words:
/// <c>{kind: words, by}</c>. An imported rule: <c>{kind: imported, pack, source_rule}</c>.
/// </summary>
internal static class LearnedFrom
{
    private const int MaxEntries = 100;
    private const int MaxCommits = 100;

    public static IReadOnlyList<RuleOrigin> Of(RuleCandidate candidate, IReadOnlyList<Correction> corrections, string approvedBy) =>
        candidate.Origin switch
        {
            RuleCandidateOrigin.Learned => Learned(corrections),
            RuleCandidateOrigin.Words => [new WordsOrigin(approvedBy)],
            RuleCandidateOrigin.Imported => [new ImportedOrigin(candidate.SourcePack!, candidate.SourceRule!)],
            _ => throw new ArgumentOutOfRangeException(nameof(candidate), "Unknown candidate origin."),
        };

    private static List<RuleOrigin> Learned(IReadOnlyList<Correction> corrections)
    {
        var origins = new List<RuleOrigin>();
        var commits = corrections
            .Where(correction => correction.Source == CorrectionSource.SilentGit && correction.CommitSha is not null)
            .Select(correction => correction.CommitSha!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxCommits)
            .ToList();
        if (commits.Count > 0)
        {
            origins.Add(new SilentGitOrigin(commits));
        }

        origins.AddRange(corrections
            .Where(correction => correction.Source == CorrectionSource.Chat)
            .Select(correction => correction.SessionId)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxEntries - origins.Count)
            .Select(session => new ChatOrigin(session)));
        return origins;
    }
}

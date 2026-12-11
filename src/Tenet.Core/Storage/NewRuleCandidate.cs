using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A rule candidate to store (ARCHITECTURE.md §5; DECISIONS P3-4). Built only through <see cref="Learned"/>,
/// <see cref="Words"/> or <see cref="Imported"/>, so each origin carries exactly the fields it has: a learned candidate
/// its cluster (its examples are the cluster's corrections, SPEC.md §7.5), a words or imported one its own examples, at
/// least one of each kind, and an imported one its pack and source rule (SPEC.md §7.20). The backtest evidence is
/// redacted JSON (SPEC.md §7.6).
/// <para>
/// The factories throw <see cref="ArgumentException"/> only for caller bugs: examples without at least one invalid and
/// one valid example, or a fix together with a fix-rejected reason. Callers that build a candidate from untrusted input
/// (a rule from words, T3.11; an imported pack, T3.13) must check both conditions themselves first and return a
/// <c>Result</c> failure, never let the exception escape.
/// </para>
/// </summary>
public sealed class NewRuleCandidate
{
    private NewRuleCandidate(
        RuleCandidateOrigin origin,
        long? clusterId,
        NewCandidateRule rule,
        IReadOnlyList<NewCandidateExample> examples,
        string? sourcePack,
        string? sourceRule,
        Redacted<string> backtestJson)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(backtestJson);
        if (rule.Fix is not null && rule.FixRejectedReason is not null)
        {
            throw new ArgumentException("A candidate keeps either its fix or the reason the fix was dropped, not both.", nameof(rule));
        }

        Origin = origin;
        ClusterId = clusterId;
        Rule = rule;
        Examples = examples;
        SourcePack = sourcePack;
        SourceRule = sourceRule;
        BacktestJson = backtestJson;
    }

    /// <summary>Where the candidate came from.</summary>
    public RuleCandidateOrigin Origin { get; }

    /// <summary>The proposed cluster of a learned candidate; null otherwise.</summary>
    public long? ClusterId { get; }

    /// <summary>The rule part.</summary>
    public NewCandidateRule Rule { get; }

    /// <summary>The examples of a words or imported candidate; empty for a learned one.</summary>
    public IReadOnlyList<NewCandidateExample> Examples { get; }

    /// <summary>The pack name of an imported candidate; null otherwise.</summary>
    public string? SourcePack { get; }

    /// <summary>The rule id in the pack of an imported candidate; null otherwise.</summary>
    public string? SourceRule { get; }

    /// <summary>The backtest evidence as JSON.</summary>
    public Redacted<string> BacktestJson { get; }

    /// <summary>A candidate generated from the proposed cluster <paramref name="clusterId"/> (SPEC.md §7.5).</summary>
    public static NewRuleCandidate Learned(long clusterId, NewCandidateRule rule, Redacted<string> backtestJson) =>
        new(RuleCandidateOrigin.Learned, clusterId, rule, [], null, null, backtestJson);

    /// <summary>A candidate from a rule stated in words, with its confirmed examples (SPEC.md §7.17).</summary>
    public static NewRuleCandidate Words(
        NewCandidateRule rule, IReadOnlyList<NewCandidateExample> examples, Redacted<string> backtestJson) =>
        new(RuleCandidateOrigin.Words, null, rule, OfEachKind(examples), null, null, backtestJson);

    /// <summary>A candidate from rule <paramref name="sourceRule"/> of pack <paramref name="sourcePack"/>, with its test cases (SPEC.md §7.20).</summary>
    public static NewRuleCandidate Imported(
        NewCandidateRule rule,
        IReadOnlyList<NewCandidateExample> examples,
        string sourcePack,
        string sourceRule,
        Redacted<string> backtestJson)
    {
        ArgumentNullException.ThrowIfNull(sourcePack);
        ArgumentNullException.ThrowIfNull(sourceRule);
        return new(RuleCandidateOrigin.Imported, null, rule, OfEachKind(examples), sourcePack, sourceRule, backtestJson);
    }

    // DECISIONS P3-4 e: validation needs code the rule must hit and code it must not hit.
    private static IReadOnlyList<NewCandidateExample> OfEachKind(IReadOnlyList<NewCandidateExample> examples)
    {
        ArgumentNullException.ThrowIfNull(examples);
        if (!examples.Any(example => example.Kind == CandidateExampleKind.Invalid)
            || !examples.Any(example => example.Kind == CandidateExampleKind.Valid))
        {
            throw new ArgumentException("A candidate needs at least one invalid and one valid example.", nameof(examples));
        }

        return [.. examples];
    }
}

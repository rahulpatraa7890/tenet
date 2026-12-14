using System.Text;
using Tenet.Core.Domain;

namespace Tenet.Agent.Review;

/// <summary>
/// The examples of a candidate as review uses them (SPEC.md §7.7 "Examples"; DECISIONS P3-9 (e), (n)): the code the rule
/// must hit and the code it must not hit. The same lists are the rule test file's cases, the conflict check's valid
/// examples and the examples an edit is validated against.
/// </summary>
public sealed record CandidateExamples(IReadOnlyList<string> Invalid, IReadOnlyList<string> Valid)
{
    /// <summary>The largest example kept, in bytes of UTF-8 (a rule test case's limit, SPEC.md §5.4).</summary>
    public const int MaxExampleBytes = 64 * 1024;

    /// <summary>The most examples kept of each kind (a rule test file's limit, SPEC.md §5.4).</summary>
    public const int MaxPerKind = 100;

    /// <summary>
    /// The examples of <paramref name="candidate"/>: for a learned one its cluster's <paramref name="corrections"/>
    /// (oldest first, each <c>before</c> invalid and each non-null <c>after</c> valid), else its stored examples in their
    /// order. An example over <see cref="MaxExampleBytes"/> is dropped, then the first <see cref="MaxPerKind"/> of each
    /// kind are kept.
    /// </summary>
    public static CandidateExamples Of(RuleCandidate candidate, IReadOnlyList<Correction> corrections)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(corrections);
        var all = candidate.Origin == RuleCandidateOrigin.Learned
            ? corrections.SelectMany(FromCorrection)
            : candidate.Examples.Select(example => (Invalid: example.Kind == CandidateExampleKind.Invalid, example.Code));
        var kept = all.Where(example => Encoding.UTF8.GetByteCount(example.Code) <= MaxExampleBytes).ToList();
        return new CandidateExamples(Take(kept, invalid: true), Take(kept, invalid: false));
    }

    private static IEnumerable<(bool Invalid, string Code)> FromCorrection(Correction correction)
    {
        yield return (true, correction.Before);
        if (correction.After is { } after)
        {
            yield return (false, after);
        }
    }

    private static List<string> Take(List<(bool Invalid, string Code)> examples, bool invalid) =>
        [.. examples.Where(example => example.Invalid == invalid).Select(example => example.Code).Take(MaxPerKind)];
}

using System.Text.Json;

namespace Tenet.Core.Checks;

/// <summary>
/// Whether two rules are the same in every field of their rule file, the rule object compared as a JSON tree with its
/// value types (SPEC.md §5.3). Saving uses it to refuse text that would load back as another rule (DECISIONS P3-1 p).
/// </summary>
public static class RuleFileComparison
{
    /// <summary>True when <paramref name="expected"/> and <paramref name="actual"/> have the same content.</summary>
    public static bool Same(RuleFile expected, RuleFile actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        return (expected.Id, expected.Summary, expected.Rationale, expected.Mode, expected.Backtest, expected.ApprovedBy, expected.ApprovedAt, expected.Fix, expected.Message)
                == (actual.Id, actual.Summary, actual.Rationale, actual.Mode, actual.Backtest, actual.ApprovedBy, actual.ApprovedAt, actual.Fix, actual.Message)
            && expected.LearnedFrom.Count == actual.LearnedFrom.Count
            && expected.LearnedFrom.Zip(actual.LearnedFrom).All(pair => SameOrigin(pair.First, pair.Second))
            && expected.Check.RuleId == actual.Check.RuleId
            && expected.Check.Language == actual.Check.Language
            && expected.Check.Files.SequenceEqual(actual.Check.Files, StringComparer.Ordinal)
            && JsonElement.DeepEquals(expected.Check.Rule, actual.Check.Rule);
    }

    // Records compare their lists by reference, so the one list-holding origin is compared by its items.
    private static bool SameOrigin(RuleOrigin expected, RuleOrigin actual) =>
        expected is SilentGitOrigin silent && actual is SilentGitOrigin other
            ? silent.Commits.SequenceEqual(other.Commits, StringComparer.Ordinal)
            : expected.Equals(actual);
}

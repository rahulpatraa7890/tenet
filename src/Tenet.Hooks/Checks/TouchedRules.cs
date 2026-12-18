using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Hooks.Checks;

/// <summary>
/// The rules one hook call's check touched, with the mode each one's rule file sets (SPEC.md §7.12; DECISIONS W4-f T4.10-1):
/// the post-tool-use check records them and the rule-health step at the end of the call reads them. One instance per hook
/// call; pre-commit, which runs health right after its check, uses <see cref="FileModesOf"/> directly.
/// </summary>
public sealed class TouchedRules
{
    /// <summary>The touched rules' file modes, by rule id; empty until a check run records them.</summary>
    public IReadOnlyDictionary<string, RuleMode> FileModes { get; private set; } = new Dictionary<string, RuleMode>(StringComparer.Ordinal);

    /// <summary>The file modes, by id, of those of <paramref name="rules"/> whose id is in <paramref name="checkedRuleIds"/>.</summary>
    public static IReadOnlyDictionary<string, RuleMode> FileModesOf(IEnumerable<RuleFile> rules, IEnumerable<string> checkedRuleIds)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(checkedRuleIds);
        var ids = checkedRuleIds.ToHashSet(StringComparer.Ordinal);
        return rules.Where(rule => ids.Contains(rule.Id)).ToDictionary(rule => rule.Id, rule => rule.Mode, StringComparer.Ordinal);
    }

    /// <summary>Keeps those of <paramref name="rules"/> whose id is in <paramref name="checkedRuleIds"/>.</summary>
    public void Record(IEnumerable<RuleFile> rules, IEnumerable<string> checkedRuleIds) => FileModes = FileModesOf(rules, checkedRuleIds);
}

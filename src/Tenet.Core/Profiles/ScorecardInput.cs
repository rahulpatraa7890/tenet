using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Core.Profiles;

/// <summary>
/// What the scorecard is computed from (SPEC.md §7.21): the window in days, the live AI edits and the breaks in it, both
/// only of models with a known name, and the rules that load now, each with
/// its mode in force.
/// </summary>
public sealed record ScorecardInput(
    int WindowDays, IReadOnlyList<ModelEditCount> Edits, IReadOnlyList<ModelRuleBreaks> Breaks, IReadOnlyList<RuleFile> Rules);

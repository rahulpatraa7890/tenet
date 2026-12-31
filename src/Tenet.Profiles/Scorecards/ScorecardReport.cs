using Tenet.Core.Checks;
using Tenet.Core.Profiles;

namespace Tenet.Profiles.Scorecards;

/// <summary>
/// What <c>tenet profiles --scorecard</c> shows: the scorecard, and the rule files that did not load (SPEC.md §7.21).
/// </summary>
public sealed record ScorecardReport(Scorecard Scorecard, IReadOnlyList<RuleFileFailure> RuleFileFailures);

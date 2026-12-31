using Tenet.Core.Storage;

namespace Tenet.Profiles.Scorecards;

/// <summary>
/// What the scorecard reads from the repository's database (SPEC.md §7.21): the two counts and the local demotions.
/// </summary>
public sealed record ScorecardStores(IModelEditCountStore Edits, IModelBreakStore Breaks, IRuleHealthStore Health);

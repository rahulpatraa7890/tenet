using Tenet.Core.Storage;

namespace Tenet.Profiles.Scorecards;

/// <summary>The two counts the scorecard reads from the repository's database (SPEC.md §7.21).</summary>
public sealed record ScorecardStores(IModelEditCountStore Edits, IModelBreakStore Breaks);

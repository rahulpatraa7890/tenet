namespace Tenet.Core.Profiles;

/// <summary>
/// Computes the model scorecard (SPEC.md §6, §7.21; FR-26): breaks per 100 live AI edits per model, in total and per
/// rule, and a comparison of two models only where the data allows. It never ranks models and uses no LLM.
/// </summary>
public interface IModelScorecard
{
    /// <summary>The scorecard of <paramref name="input"/>, every list in ordinal order of model name and rule id.</summary>
    Scorecard Compute(ScorecardInput input);
}

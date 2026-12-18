using Tenet.Core.Storage;

namespace Tenet.Checks.RuleFiles;

/// <summary>The parts of the database <c>tenet rule mode</c> updates after the rule file: the local demotions and the rules index.</summary>
public sealed record RuleModeStores(IRuleHealthStore Health, IRuleIndex Index);

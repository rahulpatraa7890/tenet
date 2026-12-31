using Tenet.Core.Results;

namespace Tenet.Agent.RulePacks;

/// <summary>
/// One <c>tenet rule import</c> run (SPEC.md §7.20): the pack's name, one item per rule handled, in pack order, and the
/// failure that stopped the run, if one did (DECISIONS P3-13 (10)); the candidates stored before it stay.
/// </summary>
public sealed record RulePackImport(string PackName, IReadOnlyList<RulePackImportItem> Items, Error? Failure);

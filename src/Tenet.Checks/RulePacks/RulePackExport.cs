namespace Tenet.Checks.RulePacks;

/// <summary>A written rule pack (SPEC.md §7.20 step 1): its name, how many rules it holds, and the warnings to print.</summary>
public sealed record RulePackExport(string Name, int RuleCount, IReadOnlyList<string> Warnings);

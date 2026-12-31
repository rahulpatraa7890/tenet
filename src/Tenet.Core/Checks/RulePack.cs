namespace Tenet.Core.Checks;

/// <summary>A rule pack to write (SPEC.md §5.8): its name, the day it was exported and its rules, in the order written.</summary>
public sealed record RulePack(string Name, DateOnly ExportedAt, IReadOnlyList<PackedRule> Rules);

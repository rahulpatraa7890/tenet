namespace Tenet.Checks.Fixes;

/// <summary>
/// One <c>tenet fix</c> (SPEC.md §2, §7.19): the repo-relative files it fixes whole (<c>--files</c>; null for the changed
/// lines, as <c>tenet check --changed</c>), the one rule it is narrowed to (<c>--rule</c>; null for all), and whether it
/// only prints the changes (<c>--dry-run</c>).
/// </summary>
public sealed record FixRequest(IReadOnlyList<string>? Files, string? RuleId, bool DryRun);

namespace Tenet.Checks.Fixes;

/// <summary>
/// A file <c>tenet fix</c> changed, or would change under <c>--dry-run</c> (SPEC.md §7.19, DECISIONS W4-f T4.15-5): its
/// repo-relative path, the number of replacements made, the ids of the rules whose fixes were made (ordinal order) and
/// the changed lines.
/// </summary>
public sealed record FixedFile(string File, int Changes, IReadOnlyList<string> RuleIds, IReadOnlyList<FixHunk> Hunks);

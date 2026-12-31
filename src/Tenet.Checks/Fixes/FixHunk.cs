namespace Tenet.Checks.Fixes;

/// <summary>
/// One changed run of lines of a fixed file, for the <c>-U0</c> diff of <c>tenet fix --dry-run</c> (SPEC.md §7.19, DECISIONS
/// W4-f T4.15-5): the old lines from 1-based <c>OldStart</c> become the new lines from <c>NewStart</c>; lines are given
/// without their line ends, and either list may be empty. Repository text, escaped before it is printed.
/// </summary>
public sealed record FixHunk(int OldStart, IReadOnlyList<string> OldLines, int NewStart, IReadOnlyList<string> NewLines);

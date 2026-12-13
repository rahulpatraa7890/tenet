namespace Tenet.Core.Git;

/// <summary>
/// The changed line ranges of one file in one commit (SPEC.md §7.6). <paramref name="Path"/> is the new path, or the old
/// one when the commit deleted the file (<paramref name="Deleted"/>); renames are a deletion and an addition.
/// </summary>
public sealed record FileLineChanges(string Path, bool Deleted, IReadOnlyList<LineChange> Changes);

/// <summary>
/// One <c>-U0</c> hunk: <paramref name="OldCount"/> lines from 1-based <paramref name="OldStart"/> were replaced by
/// <paramref name="NewCount"/> lines from <paramref name="NewStart"/>. A count of 0 means none; then its start is the line
/// after which lines were added or removed (0 for the top of the file), as git writes it.
/// </summary>
public sealed record LineChange(int OldStart, int OldCount, int NewStart, int NewCount);

namespace Tenet.Core.Git;

/// <summary>
/// One changed range on the new side of a diff: <c>LineCount</c> lines of <c>File</c> (repository-relative, forward
/// slashes) starting at 1-based <c>StartLine</c>. A hunk that only removes lines has <c>LineCount</c> 0 and
/// <c>StartLine</c> is the line after which they were removed.
/// </summary>
public sealed record DiffHunk(string File, int StartLine, int LineCount);

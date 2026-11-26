namespace Tenet.Core.Git;

/// <summary>
/// One entry of git's index: its repository-relative <paramref name="Path"/> with forward slashes, spelled as git has it,
/// and whether it is a gitlink (<paramref name="IsGitlink"/>: a submodule's commit recorded in place of a folder).
/// </summary>
public sealed record GitIndexEntry(string Path, bool IsGitlink);

namespace Tenet.Core.Git;

/// <summary>
/// One commit of the first-parent history (SPEC.md §7.6): its <paramref name="Sha"/>, its <paramref name="FirstParent"/>
/// (null for a root commit) and the repo-relative files it changed against that parent, with forward slashes.
/// </summary>
public sealed record HistoryCommit(string Sha, string? FirstParent, IReadOnlyList<string> Files);

/// <summary>One page of the history listing and how many bytes of git output it took (SPEC.md §7.13).</summary>
public sealed record HistoryPage(IReadOnlyList<HistoryCommit> Commits, int OutputBytes);

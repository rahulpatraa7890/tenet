namespace Tenet.Core.Domain;

/// <summary>
/// A git commit, identified by <c>Sha</c> and by <c>PatchId</c> (amended or rebased commits count once). Record equality
/// compares <c>Files</c> by reference; compare commits by <c>Sha</c> or <c>PatchId</c>. <c>PatchId</c> is null when the
/// commit has no diff of its own, an empty commit or a merge (ARCHITECTURE.md §5), or when its patch is over git's
/// output limit (<see cref="PatchTooLarge"/>, SPEC.md §7.1).
/// </summary>
public sealed record Commit(
    string Sha,
    string? PatchId,
    DateTimeOffset Timestamp,
    string Author,
    string Message,
    IReadOnlyList<string> Files)
{
    /// <summary>True when the commit's patch is over the <c>git log -p</c> limit, so it has no patch id (SPEC.md §7.1, §7.13).</summary>
    public bool PatchTooLarge { get; init; }
}

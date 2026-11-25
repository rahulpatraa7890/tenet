namespace Tenet.Core.Domain;

/// <summary>
/// A git commit, identified by <c>Sha</c> and by <c>PatchId</c> (amended or rebased commits count once). Record equality
/// compares <c>Files</c> by reference; compare commits by <c>Sha</c> or <c>PatchId</c>. <c>PatchId</c> is null for merge
/// and empty commits (ARCHITECTURE.md §5).
/// </summary>
public sealed record Commit(
    string Sha,
    string? PatchId,
    DateTimeOffset Timestamp,
    string Author,
    string Message,
    IReadOnlyList<string> Files);

using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A git commit to record. Free text, including each file name, is redacted (R-SEC-1); <c>Sha</c> and <c>PatchId</c>
/// are plain keys the store checks by format (SPEC.md §6). <c>PatchId</c> is null for merge and empty commits.
/// </summary>
public sealed record NewCommit(
    string Sha,
    string? PatchId,
    DateTimeOffset Timestamp,
    Redacted<string> Author,
    Redacted<string> Message,
    IReadOnlyList<Redacted<string>> Files);

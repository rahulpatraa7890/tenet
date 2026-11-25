using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>A git commit to record (R-SEC-1: every text field, including each file name, is redacted).</summary>
public sealed record NewCommit(
    Redacted<string> Sha,
    Redacted<string> PatchId,
    DateTimeOffset Timestamp,
    Redacted<string> Author,
    Redacted<string> Message,
    IReadOnlyList<Redacted<string>> Files);

using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// An AI edit to store, keyed like <see cref="NewEvent"/> by session, line offset and seq. Free text is redacted
/// (R-SEC-1); <c>SessionId</c> and <c>BeforeHash</c> are plain values the store checks by format (SPEC.md §6).
/// <c>BeforeHash</c> is null for a whole-file write.
/// </summary>
public sealed record NewAiEdit(
    string SessionId,
    long LineOffset,
    int Seq,
    Redacted<string> Model,
    Redacted<string> File,
    string? BeforeHash,
    Redacted<string> AfterText,
    DateTimeOffset Timestamp,
    AiEditSource Source);

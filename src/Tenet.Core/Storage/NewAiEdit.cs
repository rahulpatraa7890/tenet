using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>An AI edit to store (R-SEC-1: every text field is redacted). <c>BeforeHash</c> is null for a whole-file write.</summary>
public sealed record NewAiEdit(
    Redacted<string> SessionId,
    Redacted<string> Model,
    Redacted<string> File,
    Redacted<string>? BeforeHash,
    Redacted<string> AfterText,
    DateTimeOffset Timestamp,
    AiEditSource Source);

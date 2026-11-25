using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>A normalised transcript event to store (R-SEC-1: every text field is redacted).</summary>
public sealed record NewEvent(
    Redacted<string> SessionId,
    DateTimeOffset Timestamp,
    EventKind Kind,
    Redacted<string>? File,
    Redacted<string> PayloadJson);

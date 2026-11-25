using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A normalised transcript event to store. <c>LineOffset</c> is the byte position of its transcript line and <c>Seq</c>
/// its place among the items of that line, so a re-read line is never stored twice (SPEC.md §7.1 step 4). Free text
/// is redacted (R-SEC-1); <c>SessionId</c> is a plain key the store checks by format (SPEC.md §6).
/// </summary>
public sealed record NewEvent(
    string SessionId,
    long LineOffset,
    int Seq,
    DateTimeOffset Timestamp,
    EventKind Kind,
    Redacted<string>? File,
    Redacted<string> PayloadJson);

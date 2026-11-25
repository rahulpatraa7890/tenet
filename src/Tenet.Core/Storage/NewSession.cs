using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A session to register; it starts active with nothing read. Free text is redacted (R-SEC-1); <c>Id</c> is a plain
/// key the store checks by format (SPEC.md §6).
/// </summary>
public sealed record NewSession(
    string Id,
    AiTool Tool,
    Redacted<string> Model,
    Redacted<string>? TranscriptPath,
    DateTimeOffset StartedAt);

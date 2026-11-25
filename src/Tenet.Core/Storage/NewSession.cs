using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A session to register; it starts active with nothing read. Free text is redacted (R-SEC-1); <c>Id</c> and
/// <c>TranscriptPath</c> (fully qualified, reopened by <c>tenet sync</c>) are plain values the store checks (SPEC.md §6).
/// </summary>
public sealed record NewSession(
    string Id,
    AiTool Tool,
    Redacted<string> Model,
    string? TranscriptPath,
    DateTimeOffset StartedAt);

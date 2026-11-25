using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>A session to register; it starts active with nothing read (R-SEC-1: every text field is redacted).</summary>
public sealed record NewSession(
    Redacted<string> Id,
    AiTool Tool,
    Redacted<string> Model,
    Redacted<string>? TranscriptPath,
    DateTimeOffset StartedAt);

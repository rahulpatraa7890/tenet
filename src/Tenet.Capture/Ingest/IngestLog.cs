using Microsoft.Extensions.Logging;
using Tenet.Core.Capture;

namespace Tenet.Capture.Ingest;

/// <summary>
/// The warnings ingest logs (R-ERR-2, SPEC.md §7.1). They name the session and byte offsets only, never transcript text
/// (R-ERR-5); the logger redacts every line anyway (SPEC.md §5.9).
/// </summary>
internal static partial class IngestLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning,
        Message = "The transcript of session {SessionId} is missing or cannot be read; nothing was captured from it.")]
    public static partial void TranscriptMissing(ILogger logger, string sessionId);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning,
        Message = "The transcript of session {SessionId} is shorter ({Length} bytes) than its read offset {ReadOffset}, so it was replaced; reading restarts at 0.")]
    public static partial void TranscriptReplaced(ILogger logger, string sessionId, long readOffset, long length);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning,
        Message = "The transcript line at byte {LineOffset} of session {SessionId} was skipped: {Reason}.")]
    public static partial void LineSkipped(ILogger logger, long lineOffset, string sessionId, TranscriptWarningReason reason);
}

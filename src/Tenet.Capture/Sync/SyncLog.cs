using Microsoft.Extensions.Logging;

namespace Tenet.Capture.Sync;

/// <summary>The warnings <c>tenet sync</c> logs (R-ERR-2). They name the session only, never the stored path (R-ERR-5).</summary>
internal static partial class SyncLog
{
    [LoggerMessage(EventId = 20, Level = LogLevel.Warning,
        Message = "The stored transcript path of session {SessionId} is not under the Claude Code projects folder, so tenet sync did not open it.")]
    public static partial void TranscriptOutsideProjects(ILogger logger, string sessionId);
}

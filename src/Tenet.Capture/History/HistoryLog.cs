using Microsoft.Extensions.Logging;

namespace Tenet.Capture.History;

/// <summary>
/// The warnings <c>tenet sync --history</c> logs (R-ERR-2, SPEC.md §7.18). They name a transcript by its session id
/// only (its file name, checked first), never by its path, its cwd or its content (R-ERR-5); the logger redacts every
/// line anyway (SPEC.md §5.9).
/// </summary>
internal static partial class HistoryLog
{
    [LoggerMessage(EventId = 30, Level = LogLevel.Warning,
        Message = "tenet sync --history read {Limit} entries of the Claude Code projects folder and stopped listing it there; transcripts in folders past that were not read.")]
    public static partial void ProjectsListingStopped(ILogger logger, int limit);

    [LoggerMessage(EventId = 31, Level = LogLevel.Warning,
        Message = "tenet sync --history read {Limit} transcript files of one Claude Code projects folder and stopped listing it there; the rest were not read.")]
    public static partial void TranscriptListingStopped(ILogger logger, int limit);

    [LoggerMessage(EventId = 32, Level = LogLevel.Warning,
        Message = "The transcript of session {SessionId} names no cwd in its first {MaxLines} lines or first MiB, so tenet sync --history skipped it.")]
    public static partial void NoCwd(ILogger logger, string sessionId, int maxLines);

    [LoggerMessage(EventId = 33, Level = LogLevel.Warning,
        Message = "A folder under the Claude Code projects folder could not be listed, so tenet sync --history skipped it.")]
    public static partial void ListingFailed(ILogger logger);

    [LoggerMessage(EventId = 34, Level = LogLevel.Warning,
        Message = "A transcript file whose name is not a session id was skipped by tenet sync --history.")]
    public static partial void NotASessionId(ILogger logger);

    [LoggerMessage(EventId = 35, Level = LogLevel.Warning,
        Message = "The cwd recorded in the transcript of session {SessionId} cannot be resolved as a path, so tenet sync --history skipped it.")]
    public static partial void CwdUnusable(ILogger logger, string sessionId);
}

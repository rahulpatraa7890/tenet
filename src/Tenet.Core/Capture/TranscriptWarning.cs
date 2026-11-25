namespace Tenet.Core.Capture;

/// <summary>
/// A transcript line that was skipped (R-ERR-2): where it starts and why. It never holds transcript text, so it is safe
/// to log (R-ERR-5).
/// </summary>
public sealed record TranscriptWarning(long LineOffset, TranscriptWarningReason Reason);

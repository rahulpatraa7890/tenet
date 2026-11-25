namespace Tenet.Core.Capture;

/// <summary>Why a transcript line was skipped (FR-3).</summary>
public enum TranscriptWarningReason
{
    /// <summary>The line is not valid JSON, or lacks a field its kind needs.</summary>
    MalformedLine,

    /// <summary>The line is valid but of a kind the parser does not know.</summary>
    UnknownLineKind,
}

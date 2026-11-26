namespace Tenet.Capture.Ingest;

/// <summary>What one ingest of a session's transcript did (SPEC.md §7.1). None of these is an error.</summary>
public enum IngestOutcome
{
    /// <summary>New complete lines were read; their events, AI edits and the new read offset were stored together.</summary>
    Stored,

    /// <summary>The transcript has no new complete line yet; nothing was written (§7.1 step 3).</summary>
    NothingNew,

    /// <summary>
    /// The session has no transcript, or it is missing or cannot be read; logged once per session, nothing written
    /// (§7.1 step 3).
    /// </summary>
    TranscriptMissing,

    /// <summary>No session with this id is stored, so there is no read offset to continue from; nothing written.</summary>
    SessionNotStored,

    /// <summary>Another ingest of the same session stored these lines first; nothing written (§7.1 step 7).</summary>
    AlreadyIngested,
}

namespace Tenet.Capture.Ingest;

/// <summary>
/// What one ingest did (<paramref name="Outcome"/>), and the model named on the newest main-thread AI line it stored
/// (<paramref name="NewestModel"/>), or null when it stored none that names one. A hook resolves the session's current
/// model from it (SPEC.md §7.9 step 3). The model is plain text from the transcript; it is redacted before storage.
/// </summary>
public sealed record IngestReport(IngestOutcome Outcome, string? NewestModel);

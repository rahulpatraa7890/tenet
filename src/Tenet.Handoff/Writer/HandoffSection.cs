using Tenet.Core.Redaction;

namespace Tenet.Handoff.Writer;

/// <summary>
/// One session's section of HANDOFF.md (SPEC.md §5.6), every text redacted. <c>SessionId</c> and <c>Tool</c> are plain
/// keys (the session id is format-checked when stored; the tool word comes from Tenet's own table), but they are escaped
/// like every other field when written. A null or blank text, or an empty list, is no data.
/// </summary>
public sealed record HandoffSection(
    string SessionId,
    string Tool,
    Redacted<string> Model,
    DateTimeOffset UpdatedAt,
    Redacted<string>? Task,
    IReadOnlyList<Redacted<string>> Done,
    Redacted<string>? NextStep,
    IReadOnlyList<Redacted<string>> HalfDoneFiles,
    IReadOnlyList<Redacted<string>> RejectedApproaches);

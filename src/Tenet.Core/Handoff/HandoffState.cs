using Tenet.Core.Redaction;

namespace Tenet.Core.Handoff;

/// <summary>
/// A session's handoff state, built from stored state only (SPEC.md §7.10; DECISIONS P5-3). Every value is redacted
/// (R-SEC-1); <c>SessionId</c> is a plain key the store checks by format. A missing <c>Task</c> or <c>NextStep</c>, or
/// an empty list, is no data (written as <c>—</c>, §5.6). Record equality compares the lists by reference.
/// </summary>
public sealed record HandoffState(
    string SessionId,
    Redacted<string>? Task,
    IReadOnlyList<Redacted<string>> Done,
    Redacted<string>? NextStep,
    IReadOnlyList<Redacted<string>> HalfDoneFiles,
    IReadOnlyList<Redacted<string>> RejectedApproaches);

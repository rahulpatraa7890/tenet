namespace Tenet.Core.Domain;

/// <summary>
/// The current progress note for the next model, one per session (SPEC.md §5.6, §7.10). A null <c>Task</c> or
/// <c>NextStep</c>, or an empty list, is no data. Record equality compares the lists by reference; compare handoffs by
/// <c>SessionId</c>.
/// </summary>
public sealed record Handoff(
    long Id,
    string SessionId,
    string? Task,
    IReadOnlyList<string> Done,
    string? NextStep,
    IReadOnlyList<string> HalfDoneFiles,
    IReadOnlyList<string> RejectedApproaches,
    DateTimeOffset UpdatedAt);

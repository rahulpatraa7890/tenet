namespace Tenet.Core.Domain;

/// <summary>
/// The current progress note for the next model, one per session (SPEC.md §5.6). Record equality compares the lists by
/// reference; compare handoffs by <c>SessionId</c>.
/// </summary>
public sealed record Handoff(
    long Id,
    string SessionId,
    string Task,
    IReadOnlyList<string> Done,
    string? NextStep,
    IReadOnlyList<string> HalfDoneFiles,
    IReadOnlyList<string> RejectedApproaches,
    DateTimeOffset UpdatedAt);

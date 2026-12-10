namespace Tenet.Core.Domain;

/// <summary>
/// One observed case of a human changing or rejecting AI work (SPEC.md §1). <c>SessionId</c> is the session of the
/// chat message, or of the AI edits a silent correction corrects (SPEC.md §7.4); <c>CommitSha</c> is set only for a
/// silent correction; <c>After</c> is null only for a chat correction with no later AI edit to the region (§7.3).
/// <c>EvidenceRef</c> is the stored text of <see cref="Domain.EvidenceRef"/> (ARCHITECTURE.md §5).
/// </summary>
public sealed record Correction(
    long Id,
    CorrectionSource Source,
    string SessionId,
    string Model,
    string? CommitSha,
    string File,
    string Language,
    DateTimeOffset Timestamp,
    string Before,
    string? After,
    string? RuleStatement,
    long? ClusterId,
    string EvidenceRef);

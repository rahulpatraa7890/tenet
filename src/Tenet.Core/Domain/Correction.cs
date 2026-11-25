namespace Tenet.Core.Domain;

/// <summary>One observed case of a human changing or rejecting AI work (SPEC.md §1).</summary>
public sealed record Correction(
    long Id,
    CorrectionSource Source,
    string? SessionId,
    string Model,
    string? CommitSha,
    string File,
    string Before,
    string After,
    string? RuleStatement,
    long? ClusterId,
    string? EvidenceRef);

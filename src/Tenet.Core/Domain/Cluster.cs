namespace Tenet.Core.Domain;

/// <summary>
/// A group of corrections that state the same rule. <c>IndependentSize</c> counts the distinct sessions of its
/// corrections (SPEC.md §7.4); C2 sees clusters newest first by <c>CreatedAt</c>.
/// </summary>
public sealed record Cluster(
    long Id,
    string RuleStatement,
    string Language,
    ClusterStatus Status,
    string? CloseReason,
    int IndependentSize,
    DateTimeOffset CreatedAt);

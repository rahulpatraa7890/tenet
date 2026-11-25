namespace Tenet.Core.Domain;

/// <summary>A group of corrections that state the same rule; <c>IndependentSize</c> counts distinct commits or sessions.</summary>
public sealed record Cluster(
    long Id,
    string RuleStatement,
    string Language,
    ClusterStatus Status,
    string? CloseReason,
    int IndependentSize);

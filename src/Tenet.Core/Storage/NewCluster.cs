using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>A cluster to start with its first correction, whose language it takes (ARCHITECTURE.md §5). Free text is redacted (R-SEC-1).</summary>
public sealed record NewCluster(Redacted<string> RuleStatement, DateTimeOffset CreatedAt);

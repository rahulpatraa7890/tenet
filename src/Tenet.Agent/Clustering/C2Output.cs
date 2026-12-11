using System.Text.Json.Serialization;

namespace Tenet.Agent.Clustering;

/// <summary>
/// The output of call C2 (SPEC.md §9): a one-line rule statement for the correction, and the id of the shown cluster it
/// belongs to, or null for a new cluster.
/// </summary>
/// <param name="RuleStatement">The one-line rule the correction states.</param>
/// <param name="ClusterId">One of the cluster ids shown, or null for "new".</param>
public sealed record C2Output(string RuleStatement, long? ClusterId);

/// <summary>The source-generated JSON type of <see cref="C2Output"/> (R-AOT-3).</summary>
[JsonSerializable(typeof(C2Output))]
internal sealed partial class C2OutputJsonContext : JsonSerializerContext;

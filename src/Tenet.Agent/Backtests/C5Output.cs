using System.Text.Json.Serialization;

namespace Tenet.Agent.Backtests;

/// <summary>
/// The output of call C5 (SPEC.md §9; DECISIONS P3-6 (h)): whether a current hit is likely a real break of the rule, and
/// why, in one line of at most 200 characters.
/// </summary>
/// <param name="LikelyReal">True when the hit is likely a real break of the rule; false for a likely false alarm.</param>
/// <param name="Reason">One line, at most 200 characters.</param>
public sealed record C5Output([property: JsonRequired] bool LikelyReal, [property: JsonRequired] string Reason);

/// <summary>The source-generated JSON contract of <see cref="C5Output"/> (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(C5Output))]
internal sealed partial class C5OutputJsonContext : JsonSerializerContext;

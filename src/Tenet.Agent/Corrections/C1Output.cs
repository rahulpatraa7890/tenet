using System.Text.Json.Serialization;

namespace Tenet.Agent.Corrections;

/// <summary>
/// The output of call C1, "is this message a correction?" (SPEC.md §9; DECISIONS P2-16, P2-30 (g)). JSON names are
/// <c>isCorrection</c>, <c>ruleStatement</c> and <c>confidence</c>; <c>isCorrection</c> and <c>confidence</c> are required.
/// </summary>
/// <param name="IsCorrection">True when the message rejects the AI's edit and states a reusable rule.</param>
/// <param name="RuleStatement">The rule as one line of at most 300 characters, or null.</param>
/// <param name="Confidence">A finite number from 0 to 1.</param>
public sealed record C1Output(
    [property: JsonRequired] bool IsCorrection,
    string? RuleStatement,
    [property: JsonRequired] double Confidence);

/// <summary>The source-generated JSON contract of <see cref="C1Output"/> (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(C1Output))]
internal sealed partial class C1OutputJsonContext : JsonSerializerContext;

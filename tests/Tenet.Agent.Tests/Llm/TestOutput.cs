using System.Text.Json.Serialization;

namespace Tenet.Agent.Tests.Llm;

/// <summary>A typed output record shaped like C1's (SPEC.md §9), for the runner tests.</summary>
public sealed record TestOutput(bool IsCorrection, string? RuleStatement, double Confidence);

[JsonSerializable(typeof(TestOutput))]
internal sealed partial class TestOutputJsonContext : JsonSerializerContext;

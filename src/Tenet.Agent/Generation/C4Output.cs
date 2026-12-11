using System.Text.Json.Serialization;

namespace Tenet.Agent.Generation;

/// <summary>
/// The output of call C4, "write the ast-grep rule" (SPEC.md §9): the rule object as YAML text. Its <c>Fix</c> comes
/// with T3.12 (DECISIONS P3-5 a).
/// </summary>
/// <param name="RuleObject">The ast-grep rule object, as YAML text.</param>
public sealed record C4Output(string RuleObject);

/// <summary>The source-generated JSON type of <see cref="C4Output"/> (R-AOT-3).</summary>
[JsonSerializable(typeof(C4Output))]
internal sealed partial class C4OutputJsonContext : JsonSerializerContext;

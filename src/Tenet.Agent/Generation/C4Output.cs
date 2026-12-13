using System.Text.Json.Serialization;

namespace Tenet.Agent.Generation;

/// <summary>
/// The output of call C4, "write the ast-grep rule" (SPEC.md §9, §7.19): the rule object as YAML text and, optionally,
/// a fix: an ast-grep <c>fix</c> template, plain text, at most 2,000 characters (FR-24).
/// </summary>
/// <param name="RuleObject">The ast-grep rule object, as YAML text.</param>
/// <param name="Fix">The fix template, or null when the model offers none.</param>
public sealed record C4Output(string RuleObject, string? Fix = null);

/// <summary>The source-generated JSON type of <see cref="C4Output"/> (R-AOT-3).</summary>
[JsonSerializable(typeof(C4Output))]
internal sealed partial class C4OutputJsonContext : JsonSerializerContext;

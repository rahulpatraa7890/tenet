using System.Text.Json.Serialization;

namespace Tenet.Agent.Generation;

/// <summary>
/// The output of call C3, "infer the rule" (SPEC.md §9): the rule's id, summary, rationale, language, file globs and
/// fix message.
/// </summary>
/// <param name="Id">The rule id, a slug.</param>
/// <param name="Summary">One line: what the rule asks.</param>
/// <param name="Rationale">Why the rule exists.</param>
/// <param name="Language">The ast-grep language; must be the cluster's.</param>
/// <param name="FilesGlobs">The repo-relative globs of the files the rule applies to.</param>
/// <param name="Message">How to fix code that breaks the rule.</param>
public sealed record C3Output(
    string Id,
    string Summary,
    string Rationale,
    string Language,
    IReadOnlyList<string> FilesGlobs,
    string Message);

/// <summary>The source-generated JSON type of <see cref="C3Output"/> (R-AOT-3).</summary>
[JsonSerializable(typeof(C3Output))]
internal sealed partial class C3OutputJsonContext : JsonSerializerContext;

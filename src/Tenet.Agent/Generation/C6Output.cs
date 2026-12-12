using System.Text.Json.Serialization;

namespace Tenet.Agent.Generation;

/// <summary>
/// The output of call C6, "examples for a stated rule" (SPEC.md §7.17 step 2, §9): the rule's language and file globs,
/// and up to five snippets that break it and five that follow it.
/// </summary>
/// <param name="Language">The ast-grep language of the examples.</param>
/// <param name="FilesGlobs">The repo-relative globs of the files the rule applies to.</param>
/// <param name="Invalid">Code that breaks the rule.</param>
/// <param name="Valid">Code that follows it.</param>
public sealed record C6Output(
    string Language,
    IReadOnlyList<string> FilesGlobs,
    IReadOnlyList<string> Invalid,
    IReadOnlyList<string> Valid);

/// <summary>The source-generated JSON type of <see cref="C6Output"/> (R-AOT-3).</summary>
[JsonSerializable(typeof(C6Output))]
internal sealed partial class C6OutputJsonContext : JsonSerializerContext;

using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Core.Generation;

/// <summary>
/// The examples of a rule stated in words (SPEC.md §7.17; DECISIONS P3-11): the language and file globs the rule
/// applies to and its invalid and valid examples, each with who wrote it. Every text is redacted (R-SEC-1).
/// </summary>
/// <param name="Language">A canonical ast-grep language name (SPEC.md §5.3).</param>
/// <param name="Files">The file globs of the rule.</param>
/// <param name="Examples">The examples, invalid ones first, the developer's before the model's within each kind.</param>
public sealed record WordsExamples(string Language, IReadOnlyList<Redacted<string>> Files, IReadOnlyList<NewCandidateExample> Examples);

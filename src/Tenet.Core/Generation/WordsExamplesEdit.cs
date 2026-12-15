namespace Tenet.Core.Generation;

/// <summary>
/// The values a developer saved in the examples document (SPEC.md §7.17 step 3), as typed and not yet redacted: the
/// language, the file globs, and the invalid and valid examples in their order.
/// </summary>
/// <param name="Language">The language as typed.</param>
/// <param name="Files">The file globs as typed.</param>
/// <param name="Invalid">Code that breaks the rule.</param>
/// <param name="Valid">Code that follows it.</param>
public sealed record WordsExamplesEdit(string Language, IReadOnlyList<string> Files, IReadOnlyList<string> Invalid, IReadOnlyList<string> Valid);

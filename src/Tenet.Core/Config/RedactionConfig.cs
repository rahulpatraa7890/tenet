namespace Tenet.Core.Config;

/// <summary>The <c>redaction</c> section of the repo config (SPEC.md §5.2).</summary>
/// <param name="ExtraPatterns">Extra regular expressions, added to the built-in set (SPEC.md §8).</param>
public sealed record RedactionConfig(IReadOnlyList<string> ExtraPatterns);

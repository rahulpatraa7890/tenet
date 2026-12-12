namespace Tenet.Core.Checks;

/// <summary>The rule test files of a repository: those that loaded, and one failure per file that did not (SPEC.md §5.4).</summary>
public sealed record RuleTestFileSet(IReadOnlyList<RuleTestFile> Tests, IReadOnlyList<RuleTestFileFailure> Failures);

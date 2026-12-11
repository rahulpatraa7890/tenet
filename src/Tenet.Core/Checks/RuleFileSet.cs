namespace Tenet.Core.Checks;

/// <summary>
/// The rule files of a repository: the rules that loaded, and one failure per file that did not (SPEC.md §5.3, §6). A
/// rule file that fails to load is a config error and is not enforced.
/// </summary>
public sealed record RuleFileSet(IReadOnlyList<RuleFile> Rules, IReadOnlyList<RuleFileFailure> Failures);

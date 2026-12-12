namespace Tenet.Core.Checks;

/// <summary>
/// One rule test file <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> as it loaded (SPEC.md §5.4; DECISIONS P3-3 a): the
/// rule's id, the code the rule must not hit (<see cref="Valid"/>) and the code it must hit (<see cref="Invalid"/>).
/// </summary>
public sealed record RuleTestFile(string Id, IReadOnlyList<string> Valid, IReadOnlyList<string> Invalid);

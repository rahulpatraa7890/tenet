using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.Runs;

/// <summary>
/// What one <c>tenet check</c> found (SPEC.md §7.8; DECISIONS W4-d T4.5 (5), (6), W4-f T4.5-3): the check run's result, the
/// rule files that did not load (a config error; the rules that loaded were still checked), and under <c>--ci</c> the rule
/// tests' report (null otherwise).
/// </summary>
public sealed record CheckReport(CheckRunResult Run, IReadOnlyList<RuleFileFailure> RuleFileFailures, RuleTestReport? RuleTests)
{
    /// <summary>True when a block-mode violation was reported.</summary>
    public bool HasBlockViolation => Run.Reported.Any(violation => violation.Mode == Core.Domain.RuleMode.Block);

    /// <summary>
    /// True when a rule test failed: a tested rule did not pass, or a test file problem (a rule file that did not load is
    /// one of <see cref="RuleFileFailures"/> instead).
    /// </summary>
    public bool RuleTestFailed => RuleTests is { } tests && (tests.Rules.Any(rule => !rule.Passed) || tests.TestProblems.Count > 0);

    /// <summary>The local demotions the rule health evaluation after a plain check applied (SPEC.md §7.12; DECISIONS T4.5-a6).</summary>
    public IReadOnlyList<RuleDemotionNotice> Demotions { get; init; } = [];

    /// <summary>Why rule health could not be evaluated; null when it was, or under <c>--ci</c>, where it never is.</summary>
    public Error? HealthFailure { get; init; }
}

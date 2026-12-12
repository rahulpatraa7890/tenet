using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// Runs the rule tests of a repository (SPEC.md §5.4; FR-18; DECISIONS P3-3 b): every rule that loads is tested, also in
/// mode <c>off</c>. A rule with no test file and a test file with no rule fail; a rule file or test file that does not
/// load is reported and the other rules are still tested. With one rule id, only that rule is tested. Reads files only;
/// writes nothing. An engine failure (other than rejecting a rule) stops the run and is the result's failure.
/// </summary>
public sealed class RuleTestSuite
{
    private readonly IRuleFileStore store;
    private readonly IRuleTester tester;

    /// <summary>Tests the rules of <paramref name="store"/> with <paramref name="tester"/>.</summary>
    public RuleTestSuite(IRuleFileStore store, IRuleTester tester)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tester);
        this.store = store;
        this.tester = tester;
    }

    /// <summary>Tests every rule, or only <paramref name="ruleId"/> when it is given.</summary>
    public async Task<Result<RuleTestReport>> RunAsync(string? ruleId, CancellationToken cancellationToken)
    {
        var loaded = await store.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        var rules = loaded.IsSuccess ? loaded.Value.Rules.OrderBy(rule => rule.Id, StringComparer.Ordinal).ToList() : [];
        IReadOnlyList<RuleFileFailure> ruleFileFailures = loaded.IsSuccess ? loaded.Value.Failures : [new RuleFileFailure(null, loaded.Error)];
        return ruleId is null
            ? await RunAllAsync(rules, [.. ruleFileFailures.Select(failure => failure.Error.Message)], cancellationToken).ConfigureAwait(false)
            : await RunOneAsync(ruleId, rules, ruleFileFailures, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<RuleTestReport>> RunAllAsync(
        IReadOnlyList<RuleFile> rules, IReadOnlyList<string> ruleFileProblems, CancellationToken cancellationToken)
    {
        var loaded = await store.LoadAllTestsAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Report([], ruleFileProblems, [loaded.Error.Message]);
        }

        var ruleIds = rules.Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal);
        var tests = loaded.Value.Tests.ToDictionary(test => test.Id, StringComparer.Ordinal);
        var failures = loaded.Value.Failures.Where(failure => failure.RuleId is not null).ToDictionary(failure => failure.RuleId!, StringComparer.Ordinal);
        var testProblems = loaded.Value.Failures
            .Where(failure => failure.RuleId is null || !ruleIds.Contains(failure.RuleId))
            .Select(failure => failure.Error.Message)
            .Concat(loaded.Value.Tests.Where(test => !ruleIds.Contains(test.Id)).Select(test => NoRuleFor(test.Id)))
            .ToList();

        var outcomes = new List<RuleTestOutcome>();
        foreach (var rule in rules)
        {
            var outcome = failures.TryGetValue(rule.Id, out var failure)
                ? Result<RuleTestOutcome>.Success(NotTested(rule.Id, failure.Error.Message))
                : await TestAsync(rule, tests.GetValueOrDefault(rule.Id), cancellationToken).ConfigureAwait(false);
            if (!outcome.IsSuccess)
            {
                return Result<RuleTestReport>.Failure(outcome.Error);
            }

            outcomes.Add(outcome.Value);
        }

        return Report(outcomes, ruleFileProblems, testProblems);
    }

    private async Task<Result<RuleTestReport>> RunOneAsync(
        string ruleId, IReadOnlyList<RuleFile> rules, IReadOnlyList<RuleFileFailure> ruleFileFailures, CancellationToken cancellationToken)
    {
        if (rules.FirstOrDefault(rule => rule.Id == ruleId) is not { } found)
        {
            // This rule's own failure, picked by its rule id, and the problems that belong to no rule file (a name that is
            // not a slug, the folder itself); another rule's failure is not shown.
            var own = ruleFileFailures
                .Where(failure => failure.RuleId is null || failure.RuleId == ruleId)
                .Select(failure => failure.Error.Message)
                .ToList();
            return Report([], own, [$"rule '{ruleId}': no rule file {RuleFilePath(ruleId)} loads, so it was not tested."]);
        }

        var loaded = await store.LoadTestsAsync(ruleId, cancellationToken).ConfigureAwait(false);
        var outcome = loaded.IsSuccess
            ? await TestAsync(found, loaded.Value, cancellationToken).ConfigureAwait(false)
            : Result<RuleTestOutcome>.Success(NotTested(ruleId, loaded.Error.Message));
        return outcome.IsSuccess ? Report([outcome.Value], [], []) : Result<RuleTestReport>.Failure(outcome.Error);
    }

    private async Task<Result<RuleTestOutcome>> TestAsync(RuleFile rule, RuleTestFile? tests, CancellationToken cancellationToken) =>
        tests is null
            ? Result<RuleTestOutcome>.Success(NotTested(rule.Id, $"no test file {TestFilePath(rule.Id)}"))
            : await tester.TestAsync(rule.Check, rule.Fix, tests, cancellationToken).ConfigureAwait(false);

    private static RuleTestOutcome NotTested(string ruleId, string problem) => new(ruleId, 0, 0, [problem]);

    private static string NoRuleFor(string ruleId) => $"{TestFilePath(ruleId)}: no rule file {RuleFilePath(ruleId)} loads for this test file.";

    private static string RuleFilePath(string ruleId) => $".tenet/rules/{ruleId}.yml";

    private static string TestFilePath(string ruleId) => $".tenet/rules/tests/{ruleId}.test.yml";

    private static Result<RuleTestReport> Report(
        IReadOnlyList<RuleTestOutcome> rules, IReadOnlyList<string> ruleFileProblems, IReadOnlyList<string> testProblems) =>
        Result<RuleTestReport>.Success(new RuleTestReport(rules, ruleFileProblems, testProblems));
}

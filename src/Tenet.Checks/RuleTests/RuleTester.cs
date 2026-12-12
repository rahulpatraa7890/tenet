using System.Globalization;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// Runs one rule's test cases through the check engine (SPEC.md §5.4, §6; FR-18; DECISIONS P3-3 c). The engine first
/// validates the rule; then each case runs on its own as a snippet (standard input, no temporary file). The rule must hit
/// every <c>invalid</c> case and no <c>valid</c> case; only hits of this rule count. A case is named by its list and
/// 1-based index, never shown (R-ERR-5).
/// </summary>
public sealed class RuleTester : IRuleTester
{
    private readonly ICheckEngine engine;

    /// <summary>Tests rules with <paramref name="engine"/>.</summary>
    public RuleTester(ICheckEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        this.engine = engine;
    }

    /// <inheritdoc />
    public async Task<Result<RuleTestOutcome>> TestAsync(RuleCheck rule, RuleTestFile tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(tests);
        var validated = await engine.ValidateAsync(rule, cancellationToken).ConfigureAwait(false);
        if (!validated.IsSuccess)
        {
            return validated.Error.Code == ErrorCode.RuleInvalid
                ? Outcome(rule, tests, [$"the check engine rejects the rule: {validated.Error.Message}"])
                : Result<RuleTestOutcome>.Failure(validated.Error);
        }

        var problems = new List<string>();
        foreach (var (cases, mustHit, list) in new[] { (tests.Valid, false, "valid"), (tests.Invalid, true, "invalid") })
        {
            for (var index = 0; index < cases.Count; index++)
            {
                var hits = await engine.RunOnSnippetAsync([rule], cases[index], cancellationToken).ConfigureAwait(false);
                if (!hits.IsSuccess)
                {
                    if (hits.Error.Code != ErrorCode.RuleInvalid)
                    {
                        return Result<RuleTestOutcome>.Failure(hits.Error);
                    }

                    problems.Add($"the check engine rejects the rule: {hits.Error.Message}");
                    return Outcome(rule, tests, problems);
                }

                var hit = hits.Value.Any(item => item.RuleId == rule.RuleId);
                if (hit != mustHit)
                {
                    problems.Add(string.Create(CultureInfo.InvariantCulture, $"{list} case {index + 1} is {(hit ? "hit" : "not hit")}"));
                }
            }
        }

        return Outcome(rule, tests, problems);
    }

    private static Result<RuleTestOutcome> Outcome(RuleCheck rule, RuleTestFile tests, IReadOnlyList<string> problems) =>
        Result<RuleTestOutcome>.Success(new RuleTestOutcome(rule.RuleId, tests.Valid.Count, tests.Invalid.Count, problems));
}

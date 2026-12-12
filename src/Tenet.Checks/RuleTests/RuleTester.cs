using System.Globalization;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// Runs one rule's test cases through the check engine (SPEC.md §5.4, §6; FR-18; DECISIONS P3-3 c). The engine first
/// validates the rule; then each case runs on its own as a snippet (standard input, no temporary file). The rule must hit
/// every <c>invalid</c> case and no <c>valid</c> case; only hits of this rule count. When the rule has a fix, it is
/// applied to every <c>invalid</c> case the rule hits, and the fixed code must no longer be hit (SPEC.md §7.19 step 3;
/// FR-24). A case is named by its list and 1-based index, never shown (R-ERR-5).
/// </summary>
public sealed class RuleTester : IRuleTester
{
    private readonly ICheckEngine engine;
    private readonly IFixApplier fixes;

    /// <summary>Tests rules with <paramref name="engine"/>, and their fixes with <paramref name="fixes"/>.</summary>
    public RuleTester(ICheckEngine engine, IFixApplier fixes)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(fixes);
        this.engine = engine;
        this.fixes = fixes;
    }

    /// <inheritdoc />
    public async Task<Result<RuleTestOutcome>> TestAsync(RuleCheck rule, string? fix, RuleTestFile tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(tests);
        var validated = await engine.ValidateAsync(rule, cancellationToken).ConfigureAwait(false);
        if (!validated.IsSuccess)
        {
            return validated.Error.Code == ErrorCode.RuleInvalid
                ? Outcome(rule, tests, [Rejected(validated.Error)])
                : Result<RuleTestOutcome>.Failure(validated.Error);
        }

        var problems = new List<string>();
        foreach (var (cases, mustHit, list) in new[] { (tests.Valid, false, "valid"), (tests.Invalid, true, "invalid") })
        {
            for (var index = 0; index < cases.Count; index++)
            {
                var hit = await HitsAsync(rule, cases[index], cancellationToken).ConfigureAwait(false);
                if (!hit.IsSuccess)
                {
                    return Stopped(rule, tests, problems, hit.Error, Rejected(hit.Error));
                }

                if (hit.Value != mustHit)
                {
                    problems.Add(string.Create(CultureInfo.InvariantCulture, $"{list} case {index + 1} is {(hit.Value ? "hit" : "not hit")}"));
                }
                else if (mustHit && fix is not null)
                {
                    var fixedHit = await FixedCodeHitAsync(rule, fix, cases[index], cancellationToken).ConfigureAwait(false);
                    if (!fixedHit.IsSuccess)
                    {
                        return Stopped(rule, tests, problems, fixedHit.Error, "the check engine rejects the fix: " + fixedHit.Error.Message);
                    }

                    if (fixedHit.Value)
                    {
                        problems.Add(string.Create(CultureInfo.InvariantCulture, $"invalid case {index + 1} is still hit after its fix"));
                    }
                }
            }
        }

        return Outcome(rule, tests, problems);
    }

    // True when the rule hits the code; only hits of this rule count.
    private async Task<Result<bool>> HitsAsync(RuleCheck rule, string code, CancellationToken cancellationToken)
    {
        var hits = await engine.RunOnSnippetAsync([rule], code, cancellationToken).ConfigureAwait(false);
        return hits.IsSuccess
            ? Result<bool>.Success(hits.Value.Any(item => item.RuleId == rule.RuleId))
            : Result<bool>.Failure(hits.Error);
    }

    // SPEC.md §7.19 step 3: the case with the fix applied, checked again with the rule.
    private async Task<Result<bool>> FixedCodeHitAsync(RuleCheck rule, string fix, string code, CancellationToken cancellationToken)
    {
        var fixedCode = await fixes.ApplyToSnippetAsync(rule, fix, code, cancellationToken).ConfigureAwait(false);
        return fixedCode.IsSuccess
            ? await HitsAsync(rule, fixedCode.Value, cancellationToken).ConfigureAwait(false)
            : Result<bool>.Failure(fixedCode.Error);
    }

    // A rule or fix the engine rejects ends the test with a problem; any other engine failure is the result's failure.
    private static Result<RuleTestOutcome> Stopped(RuleCheck rule, RuleTestFile tests, List<string> problems, Error error, string problem)
    {
        if (error.Code != ErrorCode.RuleInvalid)
        {
            return Result<RuleTestOutcome>.Failure(error);
        }

        problems.Add(problem);
        return Outcome(rule, tests, problems);
    }

    private static string Rejected(Error error) => $"the check engine rejects the rule: {error.Message}";

    private static Result<RuleTestOutcome> Outcome(RuleCheck rule, RuleTestFile tests, IReadOnlyList<string> problems) =>
        Result<RuleTestOutcome>.Success(new RuleTestOutcome(rule.RuleId, tests.Valid.Count, tests.Invalid.Count, problems));
}

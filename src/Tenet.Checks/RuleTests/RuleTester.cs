using System.Globalization;
using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// Runs one rule's test cases through the check engine (SPEC.md §5.4, §6; FR-18; DECISIONS P3-3 c). The engine first
/// validates the rule; then each case runs on its own as a snippet (standard input, no temporary file). The rule must hit
/// every <c>invalid</c> case and no <c>valid</c> case; only hits of this rule count. When the rule has a fix, it is
/// applied to every <c>invalid</c> case the rule hits, and the fixed code must no longer be hit (SPEC.md §7.19 step 3;
/// FR-24); fixed code over the 1 MiB snippet limit is a problem of the rule. A case is named by its list and 1-based
/// index, never shown (R-ERR-5).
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
                    var fixedProblem = await FixedCodeProblemAsync(rule, fix, cases[index], cancellationToken).ConfigureAwait(false);
                    if (!fixedProblem.IsSuccess)
                    {
                        return Stopped(rule, tests, problems, fixedProblem.Error, "the check engine rejects the fix: " + fixedProblem.Error.Message);
                    }

                    if (fixedProblem.Value is { } problem)
                    {
                        problems.Add(string.Create(CultureInfo.InvariantCulture, $"invalid case {index + 1} {problem}"));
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

    // SPEC.md §7.19 step 3: the case with the fix applied, checked again with the rule. Null when the fixed code is not
    // hit; otherwise the end of the case's problem. Fixed code over the engine's snippet limit cannot be checked, which is
    // a problem of this rule, as in the fix validation.
    private async Task<Result<string?>> FixedCodeProblemAsync(RuleCheck rule, string fix, string code, CancellationToken cancellationToken)
    {
        var fixedCode = await fixes.ApplyToSnippetAsync(rule, fix, code, cancellationToken).ConfigureAwait(false);
        if (!fixedCode.IsSuccess)
        {
            return Result<string?>.Failure(fixedCode.Error);
        }

        if (Encoding.UTF8.GetByteCount(fixedCode.Value) > ICheckEngine.MaxSnippetBytes)
        {
            return Result<string?>.Success("is too large to check after its fix");
        }

        var hit = await HitsAsync(rule, fixedCode.Value, cancellationToken).ConfigureAwait(false);
        return hit.IsSuccess
            ? Result<string?>.Success(hit.Value ? "is still hit after its fix" : null)
            : Result<string?>.Failure(hit.Error);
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

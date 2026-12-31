using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Agent.Generation;

/// <summary>
/// The fix validation of SPEC.md §7.19 step 2 (FR-24), run after the four steps of §7.5 on a rule that passed them. The
/// fix must be valid <c>check.fix</c> text (§5.3, through <see cref="ICandidateRuleParser"/>); then it is applied to every
/// correction's <c>before</c> through <see cref="IFixApplier"/> (on standard input, so the temporary copy is in memory and
/// never inside the repository), and each result must equal that correction's <c>after</c> once whitespace is normalised,
/// parse with no error node (an ast-grep <c>kind: ERROR</c> rule in the rule's language), no longer be hit by the rule,
/// and, all together, be hit by no approved rule (<see cref="IRuleConflictChecker"/>, §7.7). A refusal is a reason of
/// Tenet's own that names a shown example by its label, never code, an engine message or an approved rule; any other
/// failure (the engine, the rules folder) stops generation (DECISIONS P3-5 g, P3-8 e).
/// </summary>
public sealed class FixValidator
{
    private const string EngineRefused = "ast-grep did not accept the fix.";
    private const string ParseCheckId = "tenet-parse-error";

    private readonly ICandidateRuleParser parser;
    private readonly IFixApplier fixes;
    private readonly ICheckEngine engine;
    private readonly IRuleConflictChecker conflicts;
    private readonly IRedactor redactor;

    /// <summary>
    /// Creates the validation over the parser, the fix applier, the check engine and the conflict check; the fixed code
    /// reaches the conflict check redacted (R-SEC-1).
    /// </summary>
    public FixValidator(ICandidateRuleParser parser, IFixApplier fixes, ICheckEngine engine, IRuleConflictChecker conflicts, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(fixes);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(redactor);
        this.parser = parser;
        this.fixes = fixes;
        this.engine = engine;
        this.conflicts = conflicts;
        this.redactor = redactor;
    }

    /// <summary>
    /// Null when the fix of <paramref name="candidate"/> passes on every example, otherwise the reason it was refused.
    /// <paramref name="check"/> is the rule that passed the ladder; the examples run with the ones the model saw first.
    /// </summary>
    internal async Task<Result<string?>> ValidateAsync(
        CandidateRuleText candidate, RuleCheck check, IReadOnlyList<FixExample> examples, CancellationToken cancellationToken)
    {
        var fix = candidate.Fix ?? throw new ArgumentException("The candidate has no fix to validate.", nameof(candidate));
        var parsed = parser.Parse(candidate);
        if (!parsed.IsSuccess)
        {
            return Refused("The fix is not valid check.fix text: " + parsed.Error.Message);
        }

        var ordered = examples.OrderByDescending(example => example.Before.Shown).ToList();
        if (ordered.FirstOrDefault(example => example.After is null) is { } noAfter)
        {
            return Refused($"The fix cannot be checked against {noAfter.Before.Name}: its correction has no after code.");
        }

        return await ValidateTargetsAsync(
            check,
            fix,
            [.. ordered.Select(example => new FixTarget(example.Before, code => Normalised(code) == Normalised(example.After!.Code)
                ? null
                : example.Before.Shown && example.After.Shown
                    ? $"The fix does not turn {example.Before.Label} into {example.After.Label}."
                    : "The fix does not turn an example not shown to you into its corrected code."))],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The fix validation of a rule from words or an imported rule (SPEC.md §7.19 step 2, §7.17, §7.20 step 3; DECISIONS
    /// W4-e): null when the fix of <paramref name="candidate"/> turns each of <paramref name="invalid"/> into code equal,
    /// after whitespace normalisation, to any one of <paramref name="valid"/>, and passes the other checks; otherwise the
    /// reason it was refused. Confirmed examples and test cases have no pairs, so any valid one is the corrected code of
    /// every invalid one.
    /// </summary>
    internal async Task<Result<string?>> ValidateWithValidCasesAsync(
        CandidateRuleText candidate, RuleCheck check, IReadOnlyList<RuleExample> invalid, IReadOnlyList<RuleExample> valid, CancellationToken cancellationToken)
    {
        var fix = candidate.Fix ?? throw new ArgumentException("The candidate has no fix to validate.", nameof(candidate));
        var parsed = parser.Parse(candidate);
        if (!parsed.IsSuccess)
        {
            return Refused("The fix is not valid check.fix text: " + parsed.Error.Message);
        }

        var corrected = valid.Select(example => Normalised(example.Code)).ToHashSet(StringComparer.Ordinal);
        return await ValidateTargetsAsync(
            check,
            fix,
            [.. invalid.Select(example => new FixTarget(
                example, code => corrected.Contains(Normalised(code)) ? null : $"The fix does not turn {example.Name} into a valid case."))],
            cancellationToken).ConfigureAwait(false);
    }

    // Each target in order, then one conflict check on all the fixed code.
    private async Task<Result<string?>> ValidateTargetsAsync(
        RuleCheck check, string fix, IReadOnlyList<FixTarget> targets, CancellationToken cancellationToken)
    {
        var fixedCodes = new List<string>();
        foreach (var target in targets)
        {
            var result = await FixedCodeAsync(check, fix, target, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess || result.Value.Reason is not null)
            {
                return result.IsSuccess ? Refused(result.Value.Reason!) : Result<string?>.Failure(result.Error);
            }

            fixedCodes.Add(result.Value.Code!);
        }

        var found = await conflicts.FindAsync(check.Language, [.. fixedCodes.Select(redactor.Redact)], cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<string?>.Failure(found.Error);
        }

        return found.Value.Count == 0
            ? Result<string?>.Success(null)
            : Refused($"An approved rule matches {targets[found.Value[0].ExampleIndex].Before.Name} after the fix.");
    }

    // One example: apply the fix, then the checks that need only this example, cheapest first.
    private async Task<Result<(string? Code, string? Reason)>> FixedCodeAsync(
        RuleCheck check, string fix, FixTarget target, CancellationToken cancellationToken)
    {
        var before = target.Before;
        var applied = await fixes.ApplyToSnippetAsync(check, fix, before.Code, cancellationToken).ConfigureAwait(false);
        if (!applied.IsSuccess)
        {
            return applied.Error.Code == ErrorCode.RuleInvalid ? Reason(EngineRefused) : Result<(string?, string?)>.Failure(applied.Error);
        }

        var code = applied.Value;
        if (target.Mismatch(code) is { } mismatch)
        {
            return Reason(mismatch);
        }

        if (Encoding.UTF8.GetByteCount(code) > ICheckEngine.MaxSnippetBytes)
        {
            return Reason($"The fix makes {before.Name} too large to check.");
        }

        var errors = await engine.RunOnSnippetAsync([ParseCheck(check.Language)], code, cancellationToken).ConfigureAwait(false);
        if (!errors.IsSuccess)
        {
            return Result<(string?, string?)>.Failure(errors.Error);
        }

        if (errors.Value.Count > 0)
        {
            return Reason($"The fix turns {before.Name} into code that does not parse.");
        }

        var hits = await engine.RunOnSnippetAsync([check], code, cancellationToken).ConfigureAwait(false);
        if (!hits.IsSuccess)
        {
            return hits.Error.Code == ErrorCode.RuleInvalid ? Reason(EngineRefused) : Result<(string?, string?)>.Failure(hits.Error);
        }

        return hits.Value.Count > 0
            ? Reason($"The rule still matches {before.Name} after the fix.")
            : Result<(string?, string?)>.Success((code, null));
    }

    // SPEC.md §7.19 step 2, "after normalising whitespace": every run of whitespace is one space, and the ends are trimmed.
    private static string Normalised(string code) =>
        string.Join(' ', code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Tenet's own rule that hits a parse error node of the language (ast-grep matches tree-sitter's ERROR nodes by kind).
    private static RuleCheck ParseCheck(string language)
    {
        using var rule = System.Text.Json.JsonDocument.Parse("""{"kind":"ERROR"}""");
        return new RuleCheck(ParseCheckId, language, ["**"], rule.RootElement.Clone());
    }

    private static Result<(string? Code, string? Reason)> Reason(string reason) => Result<(string?, string?)>.Success((null, reason));

    private static Result<string?> Refused(string reason) => Result<string?>.Success(reason);

    // An invalid example the fix is applied to, and the reason its fixed code is not the corrected code (null when it is).
    private sealed record FixTarget(RuleExample Before, Func<string, string?> Mismatch);
}

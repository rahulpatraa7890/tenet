using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Review;

/// <summary>
/// Approves a candidate after the developer's <c>a</c> (hard rule 12; SPEC.md §7.7; DECISIONS P3-9 (g)): the checks of
/// <see cref="ApprovalDraft"/>, then the conflict check, the rule's tests in memory on the rule file that would be
/// written, the rule test file, the rule file, the move to approved, and <see cref="ApprovedRulesRefresh"/>. The first
/// step that refuses stops the approval and the candidate stays proposed; nothing is approved in the database unless
/// both files were written. A check engine, git or database failure is the result's failure and stops the session
/// (P3-9 (r)); a file that cannot be written refuses only this approval.
/// </summary>
public sealed class RuleApproval
{
    private readonly IRuleCandidateStore candidates;
    private readonly ReviewMaterials materials;
    private readonly ApprovalDraft draft;
    private readonly IRuleConflictChecker conflicts;
    private readonly IRuleTester tester;
    private readonly IRuleFileStore ruleFiles;
    private readonly IRuleFileCreation creation;
    private readonly ApprovedRulesRefresh refresh;
    private readonly IRedactor redactor;

    public RuleApproval(
        IRuleCandidateStore candidates,
        ReviewMaterials materials,
        ApprovalDraft draft,
        IRuleConflictChecker conflicts,
        IRuleTester tester,
        IRuleFileStore ruleFiles,
        IRuleFileCreation creation,
        ApprovedRulesRefresh refresh,
        IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(tester);
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(creation);
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentNullException.ThrowIfNull(redactor);
        this.candidates = candidates;
        this.materials = materials;
        this.draft = draft;
        this.conflicts = conflicts;
        this.tester = tester;
        this.ruleFiles = ruleFiles;
        this.creation = creation;
        this.refresh = refresh;
        this.redactor = redactor;
    }

    /// <summary>Approves candidate <paramref name="candidateId"/>, or says why not.</summary>
    public async Task<Result<ReviewOutcome>> ApproveAsync(long candidateId, CancellationToken cancellationToken)
    {
        var found = await ProposedAsync(candidates, candidateId, "approval", cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess || found.Value.Refusal is not null)
        {
            return found.IsSuccess ? Result<ReviewOutcome>.Success(found.Value.Refusal!) : Result<ReviewOutcome>.Failure(found.Error);
        }

        var candidate = found.Value.Candidate!;
        var material = await materials.ForAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (!material.IsSuccess)
        {
            return Result<ReviewOutcome>.Failure(material.Error);
        }

        var drafted = await draft.DraftAsync(candidate, material.Value, cancellationToken).ConfigureAwait(false);
        if (!drafted.IsSuccess || drafted.Value.Rule is not { } rule)
        {
            return drafted.IsSuccess
                ? Result<ReviewOutcome>.Success(ReviewOutcome.Refused(drafted.Value.Refusal!))
                : Result<ReviewOutcome>.Failure(drafted.Error);
        }

        var valid = Redact(material.Value.Examples.Valid);
        var invalid = Redact(material.Value.Examples.Invalid);
        var checkedRule = await CheckAsync(candidate, rule, valid, invalid, cancellationToken).ConfigureAwait(false);
        if (!checkedRule.IsSuccess)
        {
            return Result<ReviewOutcome>.Failure(checkedRule.Error);
        }

        if (checkedRule.Value is { } refused)
        {
            return Result<ReviewOutcome>.Success(refused);
        }

        return await WriteAsync(candidateId, rule, valid, invalid, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The candidate <paramref name="candidateId"/> when it is still proposed, else the refusal of <paramref name="choice"/>.
    /// </summary>
    internal static async Task<Result<(RuleCandidate? Candidate, ReviewOutcome? Refusal)>> ProposedAsync(
        IRuleCandidateStore candidates, long candidateId, string choice, CancellationToken cancellationToken)
    {
        var found = await candidates.GetAsync(candidateId, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<(RuleCandidate?, ReviewOutcome?)>.Failure(found.Error);
        }

        return Result<(RuleCandidate?, ReviewOutcome?)>.Success(found.Value is { Status: RuleCandidateStatus.Proposed } candidate
            ? (candidate, null)
            : (null, ReviewOutcome.Refused($"{choice} refused: the candidate is no longer waiting for review.")));
    }

    /// <summary>
    /// The conflict check's answer for <paramref name="choice"/>: null when there is no conflict, a refusal for conflicts or
    /// a problem of the rules or the language, and the failure of a check engine (DECISIONS P3-9 (r)).
    /// </summary>
    internal static async Task<Result<ReviewOutcome?>> ConflictsAsync(
        IRuleConflictChecker conflicts, string language, IReadOnlyList<Redacted<string>> valid, string choice, CancellationToken cancellationToken)
    {
        var found = await conflicts.FindAsync(language, valid, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return !EngineFailures.IsRulesProblem(found.Error)
                ? Result<ReviewOutcome?>.Failure(EngineFailures.AsEngineFailure(found.Error))
                : Result<ReviewOutcome?>.Success(ReviewOutcome.Refused($"{choice} refused: the conflict check could not run: {found.Error.Message}"));
        }

        return Result<ReviewOutcome?>.Success(found.Value.Count == 0
            ? null
            : ReviewOutcome.RefusedFor(
                found.Value,
                $"{choice} refused: conflicts: the candidate's valid examples break approved rules; edit the candidate or change those rules."));
    }

    // Steps 3 and 4: the conflict check, then the rule's tests on the rule that would be written. Null when both pass.
    private async Task<Result<ReviewOutcome?>> CheckAsync(
        RuleCandidate candidate, RuleFile rule, List<Redacted<string>> valid, List<Redacted<string>> invalid, CancellationToken cancellationToken)
    {
        var conflicted = await ConflictsAsync(conflicts, candidate.Language, valid, "approval", cancellationToken).ConfigureAwait(false);
        if (!conflicted.IsSuccess || conflicted.Value is not null)
        {
            return conflicted;
        }

        var tested = await tester.TestAsync(
            rule.Check, rule.Fix, new RuleTestFile(rule.Id, Values(valid), Values(invalid)), cancellationToken).ConfigureAwait(false);
        if (!tested.IsSuccess)
        {
            return Result<ReviewOutcome?>.Failure(EngineFailures.AsEngineFailure(tested.Error));
        }

        return Result<ReviewOutcome?>.Success(tested.Value.Passed
            ? null
            : ReviewOutcome.Refused("approval refused: the rule's tests fail: " + string.Join(" ", tested.Value.Problems)));
    }

    // Steps 5 to 9: the test file, the rule file, the database, then the index and AGENTS.md as notes.
    private async Task<Result<ReviewOutcome>> WriteAsync(
        long candidateId, RuleFile rule, List<Redacted<string>> valid, List<Redacted<string>> invalid, CancellationToken cancellationToken)
    {
        var tests = await ruleFiles.SaveTestsAsync(rule.Id, valid, invalid, cancellationToken).ConfigureAwait(false);
        if (!tests.IsSuccess)
        {
            return Refused("approval refused at writing the rule test file: " + tests.Error.Message);
        }

        // Created, never written over: a rule file that appeared since the pre-check refuses the approval (DECISIONS P3-9 (w)).
        var saved = await creation.CreateAsync(rule, cancellationToken).ConfigureAwait(false);
        if (!saved.IsSuccess)
        {
            return Refused($"approval refused at writing the rule file: {saved.Error.Message} The test file .tenet/rules/tests/{rule.Id}.test.yml was written.");
        }

        var moved = await candidates.TransitionAsync(candidateId, RuleCandidateStatus.Approved, cancellationToken).ConfigureAwait(false);
        if (!moved.IsSuccess && moved.Error.Code != ErrorCode.TransitionNotAllowed)
        {
            // DECISIONS P3-9 (z): the session stops, and the developer learns that both files now exist.
            return Result<ReviewOutcome>.Failure(new Error(
                moved.Error.Code,
                $"{moved.Error.Message} .tenet/rules/{rule.Id}.yml and .tenet/rules/tests/{rule.Id}.test.yml were written, but the candidate is "
                + "still proposed: remove both files and approve again, or keep them and reject the candidate."));
        }

        if (!moved.IsSuccess || !moved.Value)
        {
            return Refused($"approval refused at storing it: the candidate is no longer waiting for review, but .tenet/rules/{rule.Id}.yml and its test file were written; remove them if the rule is not wanted.");
        }

        var notes = await refresh.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return Result<ReviewOutcome>.Success(ReviewOutcome.Done(
            ReviewOutcomeKind.Approved, $"approved: wrote .tenet/rules/{rule.Id}.yml and .tenet/rules/tests/{rule.Id}.test.yml.", notes));
    }

    private List<Redacted<string>> Redact(IReadOnlyList<string> examples) => [.. examples.Select(redactor.Redact)];

    private static List<string> Values(List<Redacted<string>> examples) => [.. examples.Select(example => example.Value)];

    private static Result<ReviewOutcome> Refused(string reason) => Result<ReviewOutcome>.Success(ReviewOutcome.Refused(reason));
}

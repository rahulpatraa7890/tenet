using System.Globalization;
using System.Text.Json;
using Tenet.Agent.Generation;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Review;

/// <summary>
/// Edits a candidate in <c>$EDITOR</c> (SPEC.md §7.7 "Edit"; DECISIONS P3-9 (b), (l), (n)). Each edit starts from the
/// stored candidate. The edited values are redacted, then checked with the validation of §7.5 step 2 on the review's
/// examples and with the conflict check; only when both pass is the edited rule backtested again and the candidate updated
/// with its new evidence (P3-9 (v)); an edit of the rule or the globs drops the stored fix (DECISIONS W4-e). An editor
/// that is missing or fails, an unchanged file, or a document that does not read changes nothing. A check engine or database failure is the
/// result's failure.
/// </summary>
public sealed class CandidateEditing
{
    private const string RedactionWouldChange =
        "edit refused: the rule object holds text that redaction changes (it looks like a secret), so it cannot be stored as validated; remove it and edit again.";

    // The stored fix_rejected_reason when an edit drops the fix (DECISIONS W4-e).
    private const string RuleEdited = "the rule was edited";

    private readonly IRuleCandidateStore candidates;
    private readonly ReviewMaterials materials;
    private readonly ITextEditor editor;
    private readonly ICandidateEditDocument document;
    private readonly RuleValidationLadder ladder;
    private readonly IRuleConflictChecker conflicts;
    private readonly IBacktester backtester;
    private readonly IRedactor redactor;

    public CandidateEditing(
        IRuleCandidateStore candidates,
        ReviewMaterials materials,
        ITextEditor editor,
        ICandidateEditDocument document,
        RuleValidationLadder ladder,
        IRuleConflictChecker conflicts,
        IBacktester backtester,
        IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(backtester);
        ArgumentNullException.ThrowIfNull(redactor);
        this.candidates = candidates;
        this.materials = materials;
        this.editor = editor;
        this.document = document;
        this.ladder = ladder;
        this.conflicts = conflicts;
        this.backtester = backtester;
        this.redactor = redactor;
    }

    /// <summary>Opens candidate <paramref name="candidateId"/> in the editor and saves the edit when it is valid.</summary>
    public async Task<Result<ReviewOutcome>> EditAsync(long candidateId, CancellationToken cancellationToken)
    {
        var found = await RuleApproval.ProposedAsync(candidates, candidateId, "edit", cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess || found.Value.Refusal is not null)
        {
            return found.IsSuccess ? Result<ReviewOutcome>.Success(found.Value.Refusal!) : Result<ReviewOutcome>.Failure(found.Error);
        }

        var candidate = found.Value.Candidate!;
        var text = document.Write(candidate.RuleId, candidate.Language, Editable(candidate));
        var edited = await editor.EditAsync(text, cancellationToken).ConfigureAwait(false);
        if (!edited.IsSuccess)
        {
            return Refused("edit: nothing was changed: " + edited.Error.Message);
        }

        if (string.Equals(edited.Value, text, StringComparison.Ordinal))
        {
            return Result<ReviewOutcome>.Success(ReviewOutcome.Done(ReviewOutcomeKind.Unchanged, "edit: the file was not changed; nothing was saved."));
        }

        var read = document.Read(edited.Value);
        if (!read.IsSuccess)
        {
            return Refused("edit refused: " + read.Error.Message);
        }

        var update = Redacted(read.Value, candidate.BacktestJson);
        if (update.CheckBody.Value != read.Value.Rule.GetRawText())
        {
            return Refused(RedactionWouldChange);
        }

        return await ValidateAndSaveAsync(candidate, update, cancellationToken).ConfigureAwait(false);
    }

    // The ladder on the review's examples, then the conflict check; the candidate is updated only when both pass.
    private async Task<Result<ReviewOutcome>> ValidateAndSaveAsync(RuleCandidate candidate, CandidateRuleUpdate update, CancellationToken cancellationToken)
    {
        var material = await materials.ForAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (!material.IsSuccess)
        {
            return Result<ReviewOutcome>.Failure(material.Error);
        }

        var examples = material.Value.Examples;
        var text = new CandidateRuleText(
            candidate.RuleId, update.Summary.Value, update.Rationale.Value, candidate.Language, [.. update.Files.Select(file => file.Value)],
            update.CheckBody.Value, update.Message.Value);
        var validated = await ladder.RunAsync(text, Examples(examples), cancellationToken).ConfigureAwait(false);
        if (!validated.IsSuccess)
        {
            return Result<ReviewOutcome>.Failure(EngineFailures.AsEngineFailure(validated.Error));
        }

        if (validated.Value.Check is not { } check)
        {
            return Refused("edit refused: " + validated.Value.Reason);
        }

        // The stored body is the validated rule object, as rule generation stores it (DECISIONS P3-4 g).
        var body = check.Rule.GetRawText();
        if (redactor.Redact(body).Value != body)
        {
            return Refused(RedactionWouldChange);
        }

        var conflicted = await RuleApproval.ConflictsAsync(
            conflicts, candidate.Language, [.. examples.Valid.Select(redactor.Redact)], "edit", cancellationToken).ConfigureAwait(false);
        if (!conflicted.IsSuccess)
        {
            return Result<ReviewOutcome>.Failure(conflicted.Error);
        }

        if (conflicted.Value is { } refusal)
        {
            return Result<ReviewOutcome>.Success(refusal);
        }

        // DECISIONS P3-9 (v): the edited rule's own evidence is stored with it, so what is shown and what the rule file's
        // backtest numbers say belong to the stored rule. A failure stops the session (exit 3 for ast-grep, else 1).
        var evidence = await backtester.RunAsync(check, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return Result<ReviewOutcome>.Failure(evidence.Error);
        }

        return await SaveAsync(
            candidate.Id,
            update with
            {
                CheckBody = redactor.Redact(body),
                BacktestJson = BacktestEvidenceJson.Serialize(evidence.Value, redactor),
                DroppedFixReason = FixStillHolds(candidate, check, update) ? null : redactor.Redact(RuleEdited),
            },
            cancellationToken).ConfigureAwait(false);
    }

    // DECISIONS W4-e: the stored fix was validated against the stored rule and globs, so an edit of either drops it. The rule
    // object is compared as a JSON tree and the globs as the same list in the same order. No fix stored: nothing to drop.
    private static bool FixStillHolds(RuleCandidate candidate, RuleCheck check, CandidateRuleUpdate update)
    {
        if (candidate.Fix is null)
        {
            return true;
        }

        using var stored = JsonDocument.Parse(candidate.CheckBody);
        return JsonElement.DeepEquals(stored.RootElement, check.Rule)
            && candidate.Files.SequenceEqual(update.Files.Select(file => file.Value), StringComparer.Ordinal);
    }

    private async Task<Result<ReviewOutcome>> SaveAsync(long candidateId, CandidateRuleUpdate update, CancellationToken cancellationToken)
    {
        var saved = await candidates.UpdateRuleAsync(candidateId, update, cancellationToken).ConfigureAwait(false);
        if (!saved.IsSuccess && saved.Error.Code != ErrorCode.TransitionNotAllowed)
        {
            return Result<ReviewOutcome>.Failure(saved.Error);
        }

        return saved.IsSuccess && saved.Value
            ? Result<ReviewOutcome>.Success(ReviewOutcome.Done(ReviewOutcomeKind.Edited, "edited: the candidate passed validation and the conflict check and was saved."))
            : Refused("edit refused: the candidate is no longer waiting for review; nothing was saved.");
    }

    private static CandidateEdit Editable(RuleCandidate candidate)
    {
        using var rule = JsonDocument.Parse(candidate.CheckBody);
        return new CandidateEdit(candidate.Summary, candidate.Rationale, candidate.Files, rule.RootElement.Clone(), candidate.Message);
    }

    // The stored evidence until the edited rule has been backtested again (DECISIONS P3-9 (v)).
    private CandidateRuleUpdate Redacted(CandidateEdit edit, string storedEvidence) => new(
        redactor.Redact(edit.Summary),
        redactor.Redact(edit.Rationale),
        [.. edit.Files.Select(redactor.Redact)],
        redactor.Redact(edit.Rule.GetRawText()),
        redactor.Redact(edit.Message),
        redactor.Redact(storedEvidence));

    // Every example is named by its kind and place, never by its text (R-ERR-5).
    private static List<RuleExample> Examples(CandidateExamples examples) =>
    [
        .. examples.Invalid.Select((code, index) => new RuleExample(Label("invalid", index), code, MustHit: true, Shown: true)),
        .. examples.Valid.Select((code, index) => new RuleExample(Label("valid", index), code, MustHit: false, Shown: true)),
    ];

    private static string Label(string kind, int index) => kind + " example " + (index + 1).ToString(CultureInfo.InvariantCulture);

    private static Result<ReviewOutcome> Refused(string reason) => Result<ReviewOutcome>.Success(ReviewOutcome.Refused(reason));
}

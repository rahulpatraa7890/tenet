using Tenet.Agent.Generation;
using Tenet.Agent.Review;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using static Tenet.Agent.Tests.Review.ReviewFakes;

namespace Tenet.Agent.Tests.Review;

// SPEC.md §7.7 "Edit"; DECISIONS P3-9 (b), (l), (n): the edit is validated with the §7.5 ladder on the review's examples
// and the conflict check, and saved only when both pass.
public sealed class CandidateEditingTests
{
    private const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";
    private const string Stored = """Route files must not call the database.|Keeps queries in one place.|src/routes/**/*.ts|{"pattern":"db.query($$$)"}|Move the call into a repository.""";

    private readonly ReviewFakes fakes = new();

    public CandidateEditingTests()
    {
        fakes.Candidates.Stored[1] = Learned();
        fakes.Corrections.InCluster.AddRange([Silent(S1, Sha1, "db.query(1);", "orders.list();"), Chat(S2, "db.query(2);", null)]);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The editor gets the stored candidate's editable fields; a valid edit with no conflict is saved.
    [Fact]
    public async Task FR09_AValidEdit_IsSaved()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("""New summary.|New rationale.|src/**/*.ts,lib/*.ts|{"pattern":"db.query"}|New message.""");

        var edited = await Editing().EditAsync(1, Token);

        Assert.Equal(ReviewOutcomeKind.Edited, edited.Value.Kind);
        Assert.Equal([Stored], fakes.Editor.Opened);
        var (id, update) = Assert.Single(fakes.Candidates.Updates);
        Assert.Equal(
            (1L, "New summary.", "New rationale.", """{"pattern":"db.query"}""", "New message."),
            (id, update.Summary.Value, update.Rationale.Value, update.CheckBody.Value, update.Message.Value));
        Assert.Equal(["src/**/*.ts", "lib/*.ts"], update.Files.Select(file => file.Value));
        Assert.Equal(["orders.list();"], Assert.Single(fakes.Conflicts.Asked));
    }

    // DECISIONS P3-9 (v): the edited rule is backtested again and its new evidence is saved with the edit, so the evidence
    // shown and the rule file's backtest numbers are those of the stored rule.
    [Fact]
    public async Task FR08_AValidEdit_IsBacktestedAgain_AndItsNewEvidenceIsSavedWithIt()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("""New summary.|New rationale.|src/**/*.ts|{"pattern":"db.query"}|New message.""");

        await Editing().EditAsync(1, Token);

        var backtested = Assert.Single(fakes.Backtester.Ran);
        Assert.Equal((CandidateRuleId, "typescript", "src/**/*.ts"), (backtested.RuleId, backtested.Language, Assert.Single(backtested.Files)));
        Assert.Equal("""{"pattern":"db.query"}""", backtested.Rule.GetRawText());
        var evidence = BacktestEvidenceJson.Parse(Assert.Single(fakes.Candidates.Updates).Update.BacktestJson.Value).Value;
        Assert.Equal((5, 3), (evidence.PastCatchCount, evidence.CurrentHitCount));
        Assert.Equal(["conflicts", "backtest", "update"], fakes.Log);
    }

    // DECISIONS W4-e: an edit that changes the rule or the globs drops the stored fix, which was validated against the old
    // rule, and stores the reason "the rule was edited".
    [Theory]
    [InlineData("""s|r|src/routes/**/*.ts|{"pattern":"db.query"}|m""")]
    [InlineData("""s|r|src/**/*.ts|{"pattern":"db.query($$$)"}|m""")]
    [InlineData("""s|r|src/routes/**/*.ts,lib/*.ts|{"pattern":"db.query($$$)"}|m""")]
    public async Task FR24_AnEditOfTheRuleOrTheFiles_DropsTheStoredFix_WithItsReason(string edit)
    {
        fakes.Candidates.Stored[1] = Learned() with { Fix = "orders.list()" };
        fakes.Editor.Edit = _ => Result<string>.Success(edit);

        Assert.Equal(ReviewOutcomeKind.Edited, (await Editing().EditAsync(1, Token)).Value.Kind);

        Assert.Equal("the rule was edited", Assert.Single(fakes.Candidates.Updates).Update.DroppedFixReason?.Value);
        Assert.Equal(((string?)null, "the rule was edited"), (fakes.Candidates.Stored[1].Fix, fakes.Candidates.Stored[1].FixRejectedReason));
    }

    // An edit of only the summary, rationale or message keeps the fix; the rule object is compared as a JSON tree, so a
    // change of spacing alone is no change.
    [Theory]
    [InlineData("""New summary.|New rationale.|src/routes/**/*.ts|{"pattern":"db.query($$$)"}|New message.""")]
    [InlineData("""s|r|src/routes/**/*.ts|{ "pattern" : "db.query($$$)" }|m""")]
    public async Task FR24_AnEditOfOtherFields_KeepsTheStoredFix(string edit)
    {
        fakes.Candidates.Stored[1] = Learned() with { Fix = "orders.list()" };
        fakes.Editor.Edit = _ => Result<string>.Success(edit);

        Assert.Equal(ReviewOutcomeKind.Edited, (await Editing().EditAsync(1, Token)).Value.Kind);

        Assert.Null(Assert.Single(fakes.Candidates.Updates).Update.DroppedFixReason);
        Assert.Equal("orders.list()", fakes.Candidates.Stored[1].Fix);
    }

    // A candidate with no stored fix has none to drop: its fix_rejected_reason from generation stays as it was.
    [Fact]
    public async Task FR24_AnEditOfTheRule_OfACandidateWithoutAFix_KeepsItsFixRejectedReason()
    {
        fakes.Candidates.Stored[1] = Learned() with { FixRejectedReason = "The fix does not turn before_1 into after_1." };
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/routes/**/*.ts|{"pattern":"db.query"}|m""");

        await Editing().EditAsync(1, Token);

        Assert.Null(Assert.Single(fakes.Candidates.Updates).Update.DroppedFixReason);
        Assert.Equal("The fix does not turn before_1 into after_1.", fakes.Candidates.Stored[1].FixRejectedReason);
    }

    // A rule that fails the ladder or conflicts is not backtested.
    [Fact]
    public async Task FR08_AnEditThatIsRefused_IsNotBacktested()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/**/*.ts|{"pattern":"orders.list"}|m""");

        await Editing().EditAsync(1, Token);

        Assert.Empty(fakes.Backtester.Ran);
        Assert.Empty(fakes.Candidates.Updates);
    }

    // A backtest failure stops the session and saves nothing: git or a timeout as it is (exit 1), ast-grep as a check
    // engine failure (exit 3).
    [Theory]
    [InlineData(ErrorCode.GitFailed)]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.CheckEngineFailed)]
    public async Task FR08_ABacktestFailure_IsAFailure_AndNothingIsSaved(ErrorCode code)
    {
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/**/*.ts|{"pattern":"db.query"}|m""");
        fakes.Backtester.Answer = Result<BacktestEvidence>.Failure(new Error(code, "failed"));

        var edited = await Editing().EditAsync(1, Token);

        Assert.Equal(code, edited.Error.Code);
        Assert.Empty(fakes.Candidates.Updates);
    }

    // The id and language are passed through the ladder unchanged (they cannot be edited).
    [Fact]
    public async Task FR09_TheLadder_GetsTheStoredIdAndLanguage()
    {
        fakes.Editor.Edit = _ => Result<string>.Success(Stored.Replace("New", "Other", StringComparison.Ordinal) + "!");

        await Editing().EditAsync(1, Token);

        Assert.Equal((CandidateRuleId, "typescript"), (fakes.Parser.Parsed[0].RuleId, fakes.Parser.Parsed[0].Language));
    }

    // The edited values are redacted before they are validated and stored.
    [Fact]
    public async Task FR09_ASecretInAnEditedField_IsStoredRedacted()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("Summary " + Key + """|r|src/**/*.ts|{"pattern":"db.query"}|m""");

        await Editing().EditAsync(1, Token);

        var update = Assert.Single(fakes.Candidates.Updates).Update;
        Assert.DoesNotContain(Key, update.Summary.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, fakes.Parser.Parsed[0].Summary, StringComparison.Ordinal);
    }

    // DECISIONS P3-9 (l): an edit whose rule object redaction would change is refused, so the stored rule is the validated one.
    [Fact]
    public async Task FR09_ARuleObjectRedactionWouldChange_IsRefused()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("s|r|src/**/*.ts|{\"pattern\":\"db.query('" + Key + "')\"}|m");

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "redact");
    }

    // EDITOR unset: edit is unavailable, with a message; nothing changes.
    [Fact]
    public async Task FR09_NoEditor_IsRefused_WithItsMessage()
    {
        fakes.Editor.Edit = _ => Result<string>.Failure(new Error(ErrorCode.EditorUnavailable, "Set EDITOR to edit a candidate."));

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "Set EDITOR");
    }

    // A non-zero exit of the editor changes nothing.
    [Fact]
    public async Task FR09_AnEditorThatFails_ChangesNothing()
    {
        fakes.Editor.Edit = _ => Result<string>.Failure(new Error(ErrorCode.EditorFailed, "The editor exited with code 1."));

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "exited with code 1");
    }

    // An unchanged file changes nothing and runs no check.
    [Fact]
    public async Task FR09_AnUnchangedFile_ChangesNothing()
    {
        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Unchanged, string.Empty);
        Assert.Empty(fakes.Parser.Parsed);
    }

    // A document that does not read is refused with its RuleInvalid reason.
    [Fact]
    public async Task FR19_AnEditedDocumentThatDoesNotRead_IsRefused()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("not five fields");

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "not a mapping");
    }

    // The ladder runs on the review's examples: a rule that misses an invalid example is refused with Tenet's reason.
    [Fact]
    public async Task FR09_AnEditThatFailsTheLadder_IsRefused_WithTheReason()
    {
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/**/*.ts|{"pattern":"db.query(1)"}|m""");

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "invalid example 2");
    }

    // A rule that fails the field rules (the parser) is refused.
    [Fact]
    public async Task FR19_AnEditThatFailsTheFieldRules_IsRefused()
    {
        fakes.Parser.Refuse = true;
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/**/*.ts|{"pattern":"db.query"}|m""");

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "'summary' is too long");
    }

    // Conflicts refuse the edit and are returned to be shown.
    [Fact]
    public async Task FR09_AnEditWithConflicts_IsRefused_AndTheConflictsReturned()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Success([new RuleConflict("other-rule", 0, 1)]);
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/**/*.ts|{"pattern":"db.query"}|m""");

        var edited = await Editing().EditAsync(1, Token);

        await AssertNothingSavedAsync(edited, ReviewOutcomeKind.Refused, "conflict");
        Assert.Equal([new RuleConflict("other-rule", 0, 1)], edited.Value.Conflicts);
    }

    // A check engine failure stops the session.
    [Fact]
    public async Task FR09_ACheckEngineFailure_IsAFailure()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(ErrorCode.CheckEngineFailed, "ast-grep timed out"));
        fakes.Editor.Edit = _ => Result<string>.Success("""s|r|src/**/*.ts|{"pattern":"db.query"}|m""");

        Assert.Equal(ErrorCode.CheckEngineFailed, (await Editing().EditAsync(1, Token)).Error.Code);
        Assert.Empty(fakes.Candidates.Updates);
    }

    // A candidate that is no longer proposed cannot be edited; the editor is not opened.
    [Fact]
    public async Task FR09_ACandidateThatIsNotWaiting_IsNotEdited()
    {
        fakes.Candidates.Stored[1] = Learned() with { Status = RuleCandidateStatus.Approved };

        await AssertNothingSavedAsync(await Editing().EditAsync(1, Token), ReviewOutcomeKind.Refused, "no longer waiting");
        Assert.Empty(fakes.Editor.Opened);
    }

    private CandidateEditing Editing() => new(
        fakes.Candidates,
        new ReviewMaterials(fakes.Corrections),
        fakes.Editor,
        fakes.Document,
        new RuleValidationLadder(fakes.Parser, fakes.Engine),
        fakes.Conflicts,
        fakes.Backtester,
        fakes.Redactor);

    private async Task AssertNothingSavedAsync(Result<ReviewOutcome> edited, ReviewOutcomeKind kind, string reason)
    {
        Assert.Equal(kind, edited.Value.Kind);
        Assert.Contains(reason, edited.Value.Message, StringComparison.Ordinal);
        Assert.Empty(fakes.Candidates.Updates);
        await Task.CompletedTask;
    }
}

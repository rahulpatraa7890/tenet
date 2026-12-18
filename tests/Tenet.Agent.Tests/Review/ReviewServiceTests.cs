using Tenet.Agent.Generation;
using Tenet.Agent.Review;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using static Tenet.Agent.Tests.Review.ReviewFakes;

namespace Tenet.Agent.Tests.Review;

// SPEC.md §7.7: review lists the proposed candidates, shows each with its evidence, examples and conflicts, and rejects
// with TransitionAsync(Rejected) only (DECISIONS P3-9 (i)).
public sealed class ReviewServiceTests
{
    private readonly ReviewFakes fakes = new();

    public ReviewServiceTests()
    {
        fakes.Candidates.Stored[2] = Learned(id: 2);
        fakes.Candidates.Stored[1] = Learned(id: 1, backtest: "not json");
        fakes.Candidates.Stored[3] = Learned(id: 3) with { Status = RuleCandidateStatus.Rejected };
        fakes.Corrections.InCluster.AddRange([Silent(S1, Sha1, "db.query(1);", "orders.list();")]);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR09_TheProposedCandidates_AreListedById()
    {
        var listed = await Service().ListAsync(Token);

        Assert.Equal([1L, 2L], listed.Value.Select(candidate => candidate.Id));
    }

    // A candidate is shown with its corrections, examples, readable evidence and conflicts.
    [Fact]
    public async Task FR09_ACandidate_IsShownWithItsEvidenceExamplesAndConflicts()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Success([new RuleConflict("other-rule", 0, 1)]);

        var shown = (await Service().ShowAsync(2, Token)).Value!;

        Assert.Equal(2, shown.Candidate.Id);
        Assert.Single(shown.Corrections);
        Assert.Equal(["db.query(1);"], shown.Examples.Invalid);
        Assert.Equal(["orders.list();"], shown.Examples.Valid);
        Assert.Equal((2, 1), (shown.Evidence!.PastCatchCount, shown.Evidence.CurrentHitCount));
        Assert.Equal([new RuleConflict("other-rule", 0, 1)], shown.Conflicts);
        Assert.Null(shown.ConflictProblem);
    }

    // Evidence that does not read is shown as unreadable (null).
    [Fact]
    public async Task FR09_UnreadableEvidence_IsShownAsUnreadable()
    {
        Assert.Null((await Service().ShowAsync(1, Token)).Value!.Evidence);
    }

    // A conflict check that cannot run is shown as a problem; a check engine failure stops the session.
    [Fact]
    public async Task FR09_AConflictCheckProblem_IsShown()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(ErrorCode.PathIsLink, ".tenet/rules is a link."));

        Assert.Equal(".tenet/rules is a link.", (await Service().ShowAsync(2, Token)).Value!.ConflictProblem);
    }

    [Fact]
    public async Task FR09_ACheckEngineFailureWhileShowing_IsAFailure()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(ErrorCode.CheckEngineFailed, "ast-grep is missing"));

        Assert.Equal(ErrorCode.CheckEngineFailed, (await Service().ShowAsync(2, Token)).Error.Code);
    }

    // A candidate decided meanwhile is not shown.
    [Fact]
    public async Task FR09_AProcessFailureOfTheCheckEngineWhileShowing_IsACheckEngineFailure()
    {
        fakes.Conflicts.Answer = Result<IReadOnlyList<RuleConflict>>.Failure(new Error(ErrorCode.ProcessStartFailed, "ast-grep did not start"));

        Assert.Equal(ErrorCode.CheckEngineFailed, (await Service().ShowAsync(2, Token)).Error.Code);
    }

    [Fact]
    public async Task FR09_ACandidateThatIsNotWaiting_IsNotShown()
    {
        Assert.Null((await Service().ShowAsync(3, Token)).Value);
    }

    // Reject moves the candidate to rejected and writes nothing else.
    [Fact]
    public async Task FR09_Reject_MovesTheCandidateToRejected_Only()
    {
        var rejected = await Service().RejectAsync(2, Token);

        Assert.Equal(ReviewOutcomeKind.Rejected, rejected.Value.Kind);
        Assert.Equal(RuleCandidateStatus.Rejected, fakes.Candidates.Stored[2].Status);
        Assert.Equal(["transition Rejected"], fakes.Log);
    }

    [Fact]
    public async Task FR09_RejectingACandidateThatIsGone_IsRefused()
    {
        Assert.Equal(ReviewOutcomeKind.Refused, (await Service().RejectAsync(9, Token)).Value.Kind);
    }

    [Fact]
    public async Task FR09_RejectingACandidateTheLifecycleRefuses_IsRefused()
    {
        fakes.Candidates.TransitionFailure = new Error(ErrorCode.TransitionNotAllowed, "not allowed");

        Assert.Equal(ReviewOutcomeKind.Refused, (await Service().RejectAsync(2, Token)).Value.Kind);
    }

    [Fact]
    public async Task FR09_ADatabaseFailureWhileRejecting_IsAFailure()
    {
        fakes.Candidates.TransitionFailure = new Error(ErrorCode.DatabaseBusy, "busy");

        Assert.Equal(ErrorCode.DatabaseBusy, (await Service().RejectAsync(2, Token)).Error.Code);
    }

    private ReviewService Service()
    {
        var materials = new ReviewMaterials(fakes.Corrections);
        var approval = new RuleApproval(
            fakes.Candidates,
            materials,
            new ApprovalDraft(fakes.Git, fakes.Rules, fakes.Parser, fakes.Clock, RuleMode.Warn),
            fakes.Conflicts,
            fakes.Tester,
            fakes.Rules,
            fakes.Rules,
            new ApprovedRulesRefresh(fakes.Rules, fakes.Index, fakes.Agents, fakes.Redactor),
            fakes.Redactor);
        var editing = new CandidateEditing(
            fakes.Candidates, materials, fakes.Editor, fakes.Document, new RuleValidationLadder(fakes.Parser, fakes.Engine), fakes.Conflicts, fakes.Backtester, fakes.Redactor);
        return new ReviewService(fakes.Candidates, materials, fakes.Conflicts, approval, editing, fakes.Redactor);
    }
}

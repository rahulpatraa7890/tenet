using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Profiles.Feedback;

namespace Tenet.Profiles.Tests.Feedback;

// FR-12, SPEC.md §7.12 (DECISIONS W4-d T4.9 (1), W4-f T4.9-1): `tenet wrong` marks only the given violation, wrong for
// mismatch and not_wanted for not-wanted, with no reason text; an unknown id is said so; a violation that is not open or
// fixed, or one of a shadow-mode rule, is refused with the reason.
public sealed class FalseAlarmMarkingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(FalseAlarmReason.Mismatch, ViolationStatus.Wrong, ViolationStatus.Open)]
    [InlineData(FalseAlarmReason.NotWanted, ViolationStatus.NotWanted, ViolationStatus.Open)]
    [InlineData(FalseAlarmReason.Mismatch, ViolationStatus.Wrong, ViolationStatus.Fixed)]
    [InlineData(FalseAlarmReason.NotWanted, ViolationStatus.NotWanted, ViolationStatus.Fixed)]
    public async Task FR12_AnOpenOrFixedViolation_IsMarked_WithTheStatusOfTheReason(
        FalseAlarmReason reason, ViolationStatus expected, ViolationStatus status)
    {
        var store = new FakeViolations(Violation(7, status), Violation(8, ViolationStatus.Open));

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, reason, Token);

        Assert.Equal(FalseAlarmMarkOutcome.Marked, marked.Value.Outcome);
        var move = Assert.Single(store.Moves);
        Assert.Equal([7L], move.Ids);
        Assert.Equal((expected, (string?)null), (move.To, move.Reason));
    }

    [Fact]
    public async Task FR12_AnUnknownId_IsSaidSo_AndNothingIsMarked()
    {
        var store = new FakeViolations(Violation(8, ViolationStatus.Open));

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, FalseAlarmReason.Mismatch, Token);

        Assert.Equal(FalseAlarmMarkOutcome.UnknownId, marked.Value.Outcome);
        Assert.Empty(store.Moves);
    }

    [Theory]
    [InlineData(ViolationStatus.Wrong, "violation 7 is already marked mismatch")]
    [InlineData(ViolationStatus.NotWanted, "violation 7 is already marked not-wanted")]
    [InlineData(ViolationStatus.Suppressed, "violation 7 is suppressed by a tenet-ignore comment")]
    [InlineData(ViolationStatus.Bypassed, "violation 7 was bypassed")]
    public async Task FR12_AViolationThatIsNotOpenOrFixed_IsRefusedWithTheReason(ViolationStatus status, string reason)
    {
        var store = new FakeViolations(Violation(7, status));

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, FalseAlarmReason.NotWanted, Token);

        Assert.Equal(FalseAlarmMarkOutcome.Refused, marked.Value.Outcome);
        Assert.StartsWith(reason, marked.Value.Refusal, StringComparison.Ordinal);
        Assert.Empty(store.Moves);
    }

    [Fact]
    public async Task FR12_AViolationOfAShadowRule_IsRefusedWithTheReason()
    {
        var store = new FakeViolations(Violation(7, ViolationStatus.Open) with { Mode = RuleMode.Shadow });

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, FalseAlarmReason.Mismatch, Token);

        Assert.Equal(FalseAlarmMarkOutcome.Refused, marked.Value.Outcome);
        Assert.Contains("shadow mode", marked.Value.Refusal, StringComparison.Ordinal);
        Assert.Empty(store.Moves);
    }

    // The violation can change between the read and the move: the store's answer counts.
    [Fact]
    public async Task FR12_AViolationGoneBeforeTheMove_IsAnUnknownId()
    {
        var store = new FakeViolations(Violation(7, ViolationStatus.Open)) { MoveAnswer = Result<bool>.Success(false) };

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, FalseAlarmReason.Mismatch, Token);

        Assert.Equal(FalseAlarmMarkOutcome.UnknownId, marked.Value.Outcome);
    }

    [Fact]
    public async Task FR12_AViolationThatChangedBeforeTheMove_IsRefused()
    {
        var store = new FakeViolations(Violation(7, ViolationStatus.Open))
        {
            MoveAnswer = Result<bool>.Failure(new Error(ErrorCode.TransitionNotAllowed, "A violation cannot move from Wrong to Wrong (R-PAT-8).")),
        };

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, FalseAlarmReason.Mismatch, Token);

        Assert.Equal(FalseAlarmMarkOutcome.Refused, marked.Value.Outcome);
        Assert.Contains("changed", marked.Value.Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR12_ADatabaseFailure_IsReturned()
    {
        var busy = new Error(ErrorCode.DatabaseBusy, "the database stayed locked.");
        var store = new FakeViolations { GetFailure = busy };

        var marked = await new FalseAlarmMarking(store).MarkAsync(7, FalseAlarmReason.Mismatch, Token);

        Assert.Equal(busy, marked.Error);
    }

    private static Violation Violation(long id, ViolationStatus status) => new(
        id,
        "no-console",
        RuleMode.Warn,
        ModelName.Unknown,
        null,
        ViolationSource.Check,
        null,
        "src/a.ts",
        3,
        new string('a', 64),
        0,
        new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
        status,
        null);

    private sealed class FakeViolations(params Violation[] stored) : IViolationStore
    {
        public List<(IReadOnlyList<long> Ids, ViolationStatus To, string? Reason)> Moves { get; } = [];

        public Result<bool> MoveAnswer { get; init; } = Result<bool>.Success(true);

        public Error? GetFailure { get; init; }

        public Task<Result<Violation?>> GetAsync(long id, CancellationToken cancellationToken) => Task.FromResult(GetFailure is { } failure
            ? Result<Violation?>.Failure(failure)
            : Result<Violation?>.Success(stored.SingleOrDefault(violation => violation.Id == id)));

        public Task<Result<bool>> TransitionAsync(
            IReadOnlyList<long> ids, ViolationStatus to, Redacted<string>? reason, CancellationToken cancellationToken)
        {
            Moves.Add((ids, to, reason?.Value));
            return Task.FromResult(MoveAnswer);
        }

        public Task<Result<IReadOnlyList<Violation>>> RecordAsync(IReadOnlyList<NewViolation> violations, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used by tenet wrong");

        public Task<Result<IReadOnlyList<Violation>>> ListOpenAsync(
            Redacted<string> file, ViolationSource source, string? sessionId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used by tenet wrong");

        public Task<Result<IReadOnlyList<Violation>>> ListMarkedAsync(Redacted<string> file, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used by tenet wrong");
    }
}

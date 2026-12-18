using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §7.8 steps 4, 6 and 7, ARCHITECTURE.md §5 and DECISIONS W4-d T4.1: violations are recorded once per rule,
// file, session, source, content hash and occurrence (not line; DECISIONS T4.3-1), each batch in one short
// transaction, and move only through the violation lifecycle (R-PAT-8).
public sealed class SqliteViolationStoreTests : IAsyncLifetime
{
    private const string OtherHash = "1f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";
    private static readonly DateTimeOffset At = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteViolationStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteViolationStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR10_Record_StoresAnOpenViolation_AndReturnsIt()
    {
        var recorded = await store.RecordAsync([New()], Token);

        var violation = Assert.Single(recorded.Value);
        Assert.Equal(
            new Violation(violation.Id, "no-db", RuleMode.Warn, "claude-opus", AiTool.ClaudeCode, ViolationSource.Hook, TestKeys.Session1,
                "src/routes/a.ts", 12, TestKeys.ContentHash, 0, At, ViolationStatus.Open, null),
            violation);
        Assert.Equal(violation, (await store.GetAsync(violation.Id, Token)).Value);
    }

    [Fact]
    public async Task FR10_RecordingTheSameContentAgain_StoresNothingNew_AndReturnsTheSameViolation()
    {
        var first = await store.RecordAsync([New()], Token);

        var second = await store.RecordAsync([New() with { Timestamp = At.AddMinutes(1), Mode = RuleMode.Block }], Token);

        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    // DECISIONS T4.3-1: a line inserted above an unchanged violation keeps its row; only the line moves.
    [Fact]
    public async Task FR10_AViolationMovedToAnotherLine_KeepsItsRow_WithTheLineUpdated()
    {
        var first = (await store.RecordAsync([New()], Token)).Value[0];

        var moved = (await store.RecordAsync([New() with { Line = 13, Timestamp = At.AddMinutes(1) }], Token)).Value[0];

        Assert.Equal(first with { Line = 13 }, moved);
        Assert.Equal(moved, (await store.GetAsync(first.Id, Token)).Value);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Fact]
    public async Task FR10_ASessionlessViolationMovedToAnotherLine_KeepsItsRow_WithTheLineUpdated()
    {
        var sessionless = New() with { Source = ViolationSource.PreCommit, SessionId = null, Tool = null };
        var first = (await store.RecordAsync([sessionless], Token)).Value[0];

        var moved = (await store.RecordAsync([sessionless with { Line = 13, Timestamp = At.AddMinutes(1) }], Token)).Value[0];

        Assert.Equal(first with { Line = 13 }, moved);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    // DECISIONS T4.3-1: a matched row in any status moves only its line; its status and reason stay as stored.
    [Theory]
    [InlineData(ViolationStatus.Fixed)]
    [InlineData(ViolationStatus.Suppressed)]
    [InlineData(ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Bypassed)]
    public async Task FR10_AMatchedRowInAnyStatus_MovesOnlyItsLine(ViolationStatus status)
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;
        var reason = status is ViolationStatus.Suppressed or ViolationStatus.Bypassed ? database.Redact("kept reason") : null;
        await store.TransitionAsync([id], status, reason, Token);
        var stored = (await store.GetAsync(id, Token)).Value!;

        var moved = (await store.RecordAsync([New() with { Line = 13, Timestamp = At.AddMinutes(1) }], Token)).Value[0];

        Assert.Equal(stored with { Line = 13 }, moved);
        Assert.Equal((status, reason?.Value), (moved.Status, moved.Reason));
        Assert.Equal(moved, (await store.GetAsync(id, Token)).Value);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    // DECISIONS T4.3-1: identical lines in one file are told apart by their occurrence.
    [Fact]
    public async Task FR10_TwoIdenticalLinesInOneFile_AreTwoViolations()
    {
        var recorded = (await store.RecordAsync([New(), New() with { Line = 14, Occurrence = 1 }], Token)).Value;

        Assert.NotEqual(recorded[0].Id, recorded[1].Id);
        Assert.Equal([(12, 0), (14, 1)], recorded.Select(violation => (violation.Line, violation.Occurrence)));
        Assert.Equal(2L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Fact]
    public async Task Record_ANegativeOccurrence_IsABug() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.RecordAsync([New() with { Occurrence = -1 }], Token));

    [Fact]
    public async Task FR10_ASessionlessViolation_IsAlsoRecordedOnce()
    {
        var sessionless = New() with { Source = ViolationSource.PreCommit, SessionId = null, Tool = null };
        var first = await store.RecordAsync([sessionless], Token);

        var second = await store.RecordAsync([sessionless], Token);

        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Fact]
    public async Task FR10_TheSameInputTwiceInOneBatch_IsOneViolation()
    {
        var recorded = await store.RecordAsync([New(), New()], Token);

        Assert.Equal(recorded.Value[0], recorded.Value[1]);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Fact]
    public async Task FR10_AnotherContentHashSessionOrSource_IsAnotherViolation()
    {
        var recorded = await store.RecordAsync(
        [
            New(),
            New() with { ContentHash = OtherHash },
            New() with { SessionId = TestKeys.Session2 },
            New() with { Source = ViolationSource.Check, SessionId = null },
            New() with { Source = ViolationSource.Ci, SessionId = null },
        ],
            Token);

        Assert.Equal(5, recorded.Value.Select(violation => violation.Id).Distinct().Count());
        Assert.Equal(ViolationSource.Check, recorded.Value[3].Source);
    }

    [Fact]
    public async Task FR12_ASuppressedViolation_IsRecordedWithItsReason()
    {
        var recorded = await store.RecordAsync(
            [New() with { Status = ViolationStatus.Suppressed, Reason = database.Redact("generated file") }], Token);

        var violation = Assert.Single(recorded.Value);
        Assert.Equal((ViolationStatus.Suppressed, "generated file"), (violation.Status, violation.Reason));
    }

    [Theory]
    [InlineData(ViolationStatus.Fixed)]
    [InlineData(ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Bypassed)]
    public async Task Record_InAnyOtherStartStatus_IsTransitionNotAllowed_AndStoresNothing(ViolationStatus status)
    {
        var reason = status == ViolationStatus.Bypassed ? database.Redact("hotfix") : null;

        var recorded = await store.RecordAsync([New(), New() with { ContentHash = OtherHash, Status = status, Reason = reason }], Token);

        Assert.Equal(ErrorCode.TransitionNotAllowed, recorded.Error.Code);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Theory]
    [InlineData("rule")]
    [InlineData("session")]
    [InlineData("hash")]
    public async Task Record_AKeyNotInItsForm_IsKeyFormatInvalid_NotEchoed_AndStoresNothing(string key)
    {
        const string Secret = "sk-ant-API03_not-a-key";
        var bad = key switch
        {
            "rule" => New() with { RuleId = Secret },
            "session" => New() with { SessionId = Secret },
            _ => New() with { ContentHash = Secret },
        };

        var recorded = await store.RecordAsync([New() with { ContentHash = OtherHash }, bad], Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, recorded.Error.Code);
        Assert.DoesNotContain(Secret, recorded.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM violations;"));
    }

    [Fact]
    public async Task Record_AnOffModeViolation_IsABug() =>
        await Assert.ThrowsAsync<ArgumentException>(() => store.RecordAsync([New() with { Mode = RuleMode.Off }], Token));

    [Fact]
    public async Task Record_ALineBeforeOne_IsABug() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.RecordAsync([New() with { Line = 0 }], Token));

    [Fact]
    public async Task Record_ASuppressionWithoutAReason_OrAReasonOnAnOpenViolation_IsABug()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => store.RecordAsync([New() with { Status = ViolationStatus.Suppressed }], Token));
        await Assert.ThrowsAsync<ArgumentException>(() => store.RecordAsync([New() with { Reason = database.Redact("why") }], Token));
    }

    [Fact]
    public async Task Get_AnUnknownId_IsNull() => Assert.Null((await store.GetAsync(42, Token)).Value);

    // SPEC.md §7.8 step 7; DECISIONS W4-d T4.3 (2): the open violations of one file, within one source and one session
    // (or none), are the ones a later check can mark fixed.
    [Fact]
    public async Task ListOpen_ReturnsTheOpenViolationsOfThatFileSourceAndSession()
    {
        var recorded = (await store.RecordAsync(
        [
            New(),
            New() with { Line = 20, ContentHash = OtherHash },
            New() with { File = database.Redact("src/routes/b.ts") },
            New() with { SessionId = TestKeys.Session2 },
            New() with { Source = ViolationSource.PreCommit, SessionId = null },
            New() with { RuleId = "no-console", Status = ViolationStatus.Suppressed, Reason = database.Redact("ok") },
        ],
            Token)).Value;
        await store.TransitionAsync([recorded[1].Id], ViolationStatus.Fixed, null, Token);

        var open = await store.ListOpenAsync(database.Redact("src/routes/a.ts"), ViolationSource.Hook, TestKeys.Session1, Token);

        Assert.Equal([recorded[0]], open.Value);
    }

    [Fact]
    public async Task ListOpen_WithoutASession_ReturnsOnlySessionlessViolations()
    {
        var recorded = (await store.RecordAsync(
            [New() with { Source = ViolationSource.PreCommit, SessionId = null }, New() with { Source = ViolationSource.PreCommit }], Token)).Value;

        var open = await store.ListOpenAsync(database.Redact("src/routes/a.ts"), ViolationSource.PreCommit, null, Token);

        Assert.Equal([recorded[0]], open.Value);
    }

    [Theory]
    [InlineData(ViolationStatus.Wrong)]
    [InlineData(ViolationStatus.NotWanted)]
    [InlineData(ViolationStatus.Fixed)]
    public async Task FR12_Transition_FromOpen_MovesTheViolation(ViolationStatus to)
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;

        var moved = await store.TransitionAsync([id], to, null, Token);

        Assert.True(moved.Value);
        Assert.Equal(to, (await store.GetAsync(id, Token)).Value!.Status);
    }

    [Fact]
    public async Task FR12_Transition_FromFixedToNotWanted_IsAllowed()
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;
        await store.TransitionAsync([id], ViolationStatus.Fixed, null, Token);

        var moved = await store.TransitionAsync([id], ViolationStatus.NotWanted, null, Token);

        Assert.True(moved.Value);
        Assert.Equal(ViolationStatus.NotWanted, (await store.GetAsync(id, Token)).Value!.Status);
    }

    // Owner decision 2026-12-14: recording a hit that comes back returns the fixed row unchanged; the caller reopens it.
    [Fact]
    public async Task FR10_AFixedViolationWhoseHitCameBack_IsReturnedFixed_AndCanBeReopened()
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;
        await store.TransitionAsync([id], ViolationStatus.Fixed, null, Token);

        var again = await store.RecordAsync([New()], Token);
        var reopened = await store.TransitionAsync([id], ViolationStatus.Open, null, Token);

        Assert.Equal((id, ViolationStatus.Fixed), (again.Value[0].Id, again.Value[0].Status));
        Assert.True(reopened.Value);
        Assert.Equal(ViolationStatus.Open, (await store.GetAsync(id, Token)).Value!.Status);
    }

    // DECISIONS W4-f T4.3-3: a suppressed row whose comment was removed, or a bypassed row whose hit is committed again
    // without TENET_BYPASS, moves back to open.
    [Theory]
    [InlineData(ViolationStatus.Suppressed)]
    [InlineData(ViolationStatus.Bypassed)]
    public async Task FR12_ASuppressedOrBypassedViolation_CanBeReopened(ViolationStatus closed)
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;
        await store.TransitionAsync([id], closed, database.Redact("legacy"), Token);

        var reopened = await store.TransitionAsync([id], ViolationStatus.Open, null, Token);

        Assert.True(reopened.Value);
        Assert.Equal(ViolationStatus.Open, (await store.GetAsync(id, Token)).Value!.Status);
    }

    // DECISIONS T4.3-8: any move back to open clears the stored reason, so an open row never has one.
    [Theory]
    [InlineData(ViolationStatus.Suppressed)]
    [InlineData(ViolationStatus.Bypassed)]
    public async Task FR12_AMoveBackToOpen_ClearsTheStoredReason(ViolationStatus closed)
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;
        await store.TransitionAsync([id], closed, database.Redact("legacy"), Token);

        await store.TransitionAsync([id], ViolationStatus.Open, null, Token);

        var reopened = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal((ViolationStatus.Open, (string?)null), (reopened.Status, reopened.Reason));
    }

    // DECISIONS W4-d T4.3 (3): the wrong and not_wanted marks of one file, whatever the session or source, are the ones that
    // hide later hits of the same rule and content.
    [Fact]
    public async Task FR12_ListMarked_ReturnsTheWrongAndNotWantedViolationsOfThatFile_InAnySessionOrSource()
    {
        var recorded = (await store.RecordAsync(
        [
            New(),
            New() with { SessionId = TestKeys.Session2, ContentHash = OtherHash },
            New() with { Source = ViolationSource.PreCommit, SessionId = null },
            New() with { File = database.Redact("src/routes/b.ts") },
            New() with { RuleId = "no-console" },
        ],
            Token)).Value;
        await store.TransitionAsync([recorded[0].Id, recorded[3].Id], ViolationStatus.Wrong, null, Token);
        await store.TransitionAsync([recorded[1].Id], ViolationStatus.NotWanted, null, Token);
        await store.TransitionAsync([recorded[2].Id], ViolationStatus.Fixed, null, Token);

        var marked = await store.ListMarkedAsync(database.Redact("src/routes/a.ts"), Token);

        Assert.Equal(
            [recorded[0] with { Status = ViolationStatus.Wrong }, recorded[1] with { Status = ViolationStatus.NotWanted }],
            marked.Value);
    }

    [Fact]
    public async Task FR21_Transition_ToBypassed_KeepsTheReason()
    {
        var ids = (await store.RecordAsync([New(), New() with { Line = 30, Occurrence = 1 }], Token)).Value.Select(violation => violation.Id).ToList();

        var moved = await store.TransitionAsync(ids, ViolationStatus.Bypassed, database.Redact("release hotfix"), Token);

        Assert.True(moved.Value);
        foreach (var id in ids)
        {
            var violation = (await store.GetAsync(id, Token)).Value!;
            Assert.Equal((ViolationStatus.Bypassed, "release hotfix"), (violation.Status, violation.Reason));
        }
    }

    [Fact]
    public async Task FR12_MarkingAWrongViolationAgain_IsTransitionNotAllowed_AndChangesNothing()
    {
        var ids = (await store.RecordAsync([New(), New() with { Line = 30, Occurrence = 1 }], Token)).Value.Select(violation => violation.Id).ToList();
        await store.TransitionAsync([ids[0]], ViolationStatus.Wrong, null, Token);

        var moved = await store.TransitionAsync(ids, ViolationStatus.NotWanted, null, Token);

        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
        Assert.Equal(ViolationStatus.Wrong, (await store.GetAsync(ids[0], Token)).Value!.Status);
        Assert.Equal(ViolationStatus.Open, (await store.GetAsync(ids[1], Token)).Value!.Status);
    }

    [Fact]
    public async Task Transition_AnUnknownId_IsFalse_AndChangesNothing()
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;

        var moved = await store.TransitionAsync([id, id + 1], ViolationStatus.Wrong, null, Token);

        Assert.False(moved.Value);
        Assert.Equal(ViolationStatus.Open, (await store.GetAsync(id, Token)).Value!.Status);
    }

    [Fact]
    public async Task Transition_OfNoIds_IsTrue_AndOpensNoWriteTransaction()
    {
        var tracing = new TracingConnectionFactory(database.Connections);

        var moved = await new SqliteViolationStore(tracing).TransitionAsync([], ViolationStatus.Fixed, null, Token);

        Assert.True(moved.Value);
        Assert.Empty(tracing.Statements);
    }

    // The first problem in list order is reported: here the unknown id comes before the illegal move.
    [Fact]
    public async Task Transition_OfAMixedBatch_ReportsTheFirstProblemInListOrder()
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;
        await store.TransitionAsync([id], ViolationStatus.Wrong, null, Token);

        var unknownFirst = await store.TransitionAsync([id + 1, id], ViolationStatus.NotWanted, null, Token);
        var illegalFirst = await store.TransitionAsync([id, id + 1], ViolationStatus.NotWanted, null, Token);

        Assert.False(unknownFirst.Value);
        Assert.Equal(ErrorCode.TransitionNotAllowed, illegalFirst.Error.Code);
    }

    [Fact]
    public async Task Transition_WithoutTheReasonOnlySuppressionAndBypassCarry_IsABug()
    {
        var id = (await store.RecordAsync([New()], Token)).Value[0].Id;

        await Assert.ThrowsAsync<ArgumentException>(() => store.TransitionAsync([id], ViolationStatus.Bypassed, null, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => store.TransitionAsync([id], ViolationStatus.Fixed, database.Redact("why"), Token));
    }

    private NewViolation New() => new(
        "no-db",
        RuleMode.Warn,
        database.Redact("claude-opus"),
        AiTool.ClaudeCode,
        ViolationSource.Hook,
        TestKeys.Session1,
        database.Redact("src/routes/a.ts"),
        12,
        TestKeys.ContentHash,
        0,
        At,
        ViolationStatus.Open,
        null);

    private static CancellationToken Token => StoreDatabase.Token;
}

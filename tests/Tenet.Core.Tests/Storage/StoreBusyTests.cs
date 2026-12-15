using Microsoft.Data.Sqlite;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §6 (IRedactor row) and §5.7: a store write that finds the database still locked returns DatabaseBusy as a
// Result instead of throwing, so a hook can fail open. Another connection holds the write lock; the store's own
// connections use the hook busy timeout (250 ms).
public sealed class StoreBusyTests : IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 40, 0, TimeSpan.Zero);
    private static readonly TimeSpan HookBusyTimeout = TimeSpan.FromMilliseconds(250);

    private StoreDatabase database = null!;
    private SqliteConnection holder = null!;
    private SqliteTransaction writeLock = null!;
    private ISqliteConnectionFactory shortWait = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        Assert.True((await new SqliteSessionStore(database.Connections).AddAsync(
            new NewSession(TestKeys.Session1, AiTool.ClaudeCode, database.Redact("m"), null, At), Token)).IsSuccess);

        holder = await database.Connections.OpenAsync(Token);
        writeLock = holder.BeginTransaction(deferred: false);
        shortWait = new SqliteConnectionFactory(database.DatabasePath, HookBusyTimeout);
    }

    public async ValueTask DisposeAsync()
    {
        await writeLock.DisposeAsync();
        await holder.DisposeAsync();
        database.Dispose();
    }

    [Fact]
    public async Task SessionStore_Add_WhileLocked_ReturnsDatabaseBusy()
    {
        var added = await new SqliteSessionStore(shortWait).AddAsync(
            new NewSession(TestKeys.Session2, AiTool.Cursor, database.Redact("m"), null, At), Token);

        AssertBusy(added);
    }

    [Fact]
    public async Task SessionStore_NoteTranscriptMissing_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteSessionStore(shortWait).NoteTranscriptMissingAsync(TestKeys.Session1, Token));

    [Fact]
    public async Task SessionStore_UpdateState_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteSessionStore(shortWait).UpdateStateAsync(
            TestKeys.Session1, database.Redact("m"), SessionStatus.Ended, At, Token));

    [Fact]
    public async Task EventStore_Add_WhileLocked_ReturnsDatabaseBusy()
    {
        var added = await new SqliteEventStore(shortWait).AddAsync(
            new NewEvent(TestKeys.Session1, 0, 0, At, EventKind.UserMessage, null, database.Redact("{}")), Token);

        AssertBusy(added);
    }

    [Fact]
    public async Task AiEditStore_Add_WhileLocked_ReturnsDatabaseBusy()
    {
        var added = await new SqliteAiEditStore(shortWait).AddAsync(
            new NewAiEdit(
                TestKeys.Session1, 0, 0, database.Redact("m"), database.Redact("a.ts"), null, database.Redact("x"), At, AiEditSource.Live),
            Token);

        AssertBusy(added);
    }

    [Fact]
    public async Task CommitStore_Add_WhileLocked_ReturnsDatabaseBusy()
    {
        var added = await new SqliteCommitStore(shortWait).AddAsync(
            new NewCommit(TestKeys.Sha, null, At, database.Redact("a"), database.Redact("m"), []), Token);

        AssertBusy(added);
    }

    [Fact]
    public async Task CorrectionStore_Add_WhileLocked_ReturnsDatabaseBusy()
    {
        var added = await new SqliteCorrectionStore(shortWait).AddAsync(
            new NewCorrection(
                EvidenceRef.ForChat(TestKeys.Session1, 0, 0),
                database.Redact("m"),
                database.Redact("a.ts"),
                database.Redact("typescript"),
                At,
                database.Redact("b"),
                null,
                database.Redact("r")),
            Token);

        AssertBusy(added);
    }

    [Fact]
    public async Task ClusterStore_Add_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteClusterStore(shortWait).AddAsync(new NewCluster(database.Redact("r"), At), 1, Token));

    [Fact]
    public async Task ClusterStore_AddCorrection_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteClusterStore(shortWait).AddCorrectionAsync(1, 1, database.Redact("r"), 3, Token));

    [Fact]
    public async Task ClusterStore_CloseNotExpressible_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteClusterStore(shortWait).CloseNotExpressibleAsync(1, Token));

    [Fact]
    public async Task RuleCandidateStore_Add_WhileLocked_ReturnsDatabaseBusy()
    {
        var rule = new NewCandidateRule(
            "no-db",
            database.Redact("s"),
            database.Redact("r"),
            "typescript",
            [database.Redact("src/**/*.ts")],
            database.Redact("{}"),
            null,
            null,
            database.Redact("m"));
        NewCandidateExample[] examples =
        [
            new(CandidateExampleKind.Invalid, database.Redact("db.query(1);"), CandidateExampleSource.Developer),
            new(CandidateExampleKind.Valid, database.Redact("repo.list();"), CandidateExampleSource.Llm),
        ];

        AssertBusy(await new SqliteRuleCandidateStore(shortWait).AddAsync(
            NewRuleCandidate.Words(rule, examples, database.Redact("{}")), Token));
    }

    [Fact]
    public async Task RuleCandidateStore_Transition_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteRuleCandidateStore(shortWait).TransitionAsync(1, RuleCandidateStatus.Approved, Token));

    [Fact]
    public async Task RuleCandidateStore_UpdateRule_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteRuleCandidateStore(shortWait).UpdateRuleAsync(
            1,
            new CandidateRuleUpdate(database.Redact("s"), database.Redact("r"), [database.Redact("src/*.ts")], database.Redact("{}"), database.Redact("m"), database.Redact("{}")),
            Token));

    [Fact]
    public async Task ViolationStore_Record_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteViolationStore(shortWait).RecordAsync(
            [
                new NewViolation(
                    "no-db", RuleMode.Warn, database.Redact("m"), AiTool.ClaudeCode, ViolationSource.Hook, TestKeys.Session1,
                    database.Redact("src/a.ts"), 1, TestKeys.ContentHash, 0, At, ViolationStatus.Open, null),
            ],
            Token));

    [Fact]
    public async Task ViolationStore_Transition_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteViolationStore(shortWait).TransitionAsync([1], ViolationStatus.Wrong, null, Token));

    [Fact]
    public async Task RuleHealthStore_Demote_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteRuleHealthStore(shortWait).DemoteAsync(
            new RuleLocalDemotion("no-db", RuleMode.Warn, 0.4, 20, At), Token));

    [Fact]
    public async Task RuleHealthStore_ClearDemotion_WhileLocked_ReturnsDatabaseBusy() =>
        AssertBusy(await new SqliteRuleHealthStore(shortWait).ClearDemotionAsync("no-db", Token));

    private static CancellationToken Token => StoreDatabase.Token;

    private static void AssertBusy<T>(Result<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseBusy, result.Error.Code);
    }
}

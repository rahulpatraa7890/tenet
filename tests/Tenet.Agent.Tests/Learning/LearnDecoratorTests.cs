using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Learning;

// DECISIONS P2-32 (b), (f): the decorators (R-PAT-7) of one learn run. The tally counts the usage rows the run writes
// for the cost line of SPEC.md §9.1; the renewing stores renew the learn lease after each LLM call (each usage row)
// and after each commit the silent detector stores, and stop the run when the lease was lost.
public sealed class LearnDecoratorTests : IAsyncLifetime
{
    private const string Sha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";

    private LeaseFixture fixture = null!;

    public async ValueTask InitializeAsync() => fixture = await LeaseFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Tally_CountsCallsMade_CacheAnswers_AndTokensByKind()
    {
        var tally = new LlmUsageTally(fixture.Database.Usage);

        await tally.AddAsync(Usage(new LlmTokenCounts(100, 20, 5, 7), LlmCallOutcome.Valid, fromCache: false), Token);
        await tally.AddAsync(Usage(new LlmTokenCounts(50, 0, 0, 3), LlmCallOutcome.Invalid, fromCache: false), Token);
        await tally.AddAsync(Usage(LlmTokenCounts.None, LlmCallOutcome.Failed, fromCache: false), Token);
        await tally.AddAsync(Usage(LlmTokenCounts.None, LlmCallOutcome.Valid, fromCache: true), Token);

        Assert.Equal(new LlmUsageTotals(3, 1, new LlmTokenCounts(150, 20, 5, 10)), tally.Totals);
        Assert.Equal(["4"], await fixture.Database.RowsAsync("SELECT CAST(COUNT(*) AS TEXT) FROM llm_usage;"));
    }

    [Fact]
    public async Task Tally_DoesNotCount_ARowTheStoreRefused()
    {
        var tally = new LlmUsageTally(fixture.Database.Usage);

        var added = await tally.AddAsync(Usage(LlmTokenCounts.None, LlmCallOutcome.Valid, fromCache: false) with { CallId = "bad id!" }, Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(new LlmUsageTotals(0, 0, LlmTokenCounts.None), tally.Totals);
    }

    [Fact]
    public async Task RenewingUsageStore_AfterEachRow_RenewsTheLease()
    {
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(5);

        var added = await new LeaseRenewingUsageStore(fixture.Database.Usage, lease).AddAsync(Usage(LlmTokenCounts.None, LlmCallOutcome.Valid, false), Token);

        Assert.True(added.Value);
        Assert.Equal($"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + TimeSpan.FromMinutes(20))}", await fixture.RowAsync());
    }

    [Fact]
    public async Task RenewingUsageStore_WhenTheLeaseWasLost_KeepsTheRow_AndIsLeaseLost()
    {
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(15);
        await fixture.NewLease().TakeAsync(Token);

        var added = await new LeaseRenewingUsageStore(fixture.Database.Usage, lease).AddAsync(Usage(LlmTokenCounts.None, LlmCallOutcome.Valid, false), Token);

        Assert.Equal(ErrorCode.LeaseLost, added.Error.Code);
        Assert.Equal(["1"], await fixture.Database.RowsAsync("SELECT CAST(COUNT(*) AS TEXT) FROM llm_usage;"));
    }

    [Fact]
    public async Task RenewingCommitScanStore_AfterEachStoredCommit_RenewsTheLease_AndPassesReadsThrough()
    {
        var commits = new SqliteCommitStore(fixture.Database.Connections);
        Assert.True((await commits.AddAsync(
            new NewCommit(Sha, null, AgentTestDatabase.Now, fixture.Database.Redactor.Redact("a"), fixture.Database.Redactor.Redact("m"), []), Token)).Value);
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(3);
        var store = new LeaseRenewingCommitScanStore(new SqliteCommitStore(fixture.Database.Connections), lease);

        Assert.Single((await store.ListUnscannedAsync(Token)).Value);
        Assert.False((await store.IsPatchScannedAsync(Sha, Sha, Token)).Value);
        var marked = await store.MarkScannedAsync(Sha, fixture.Clock.UtcNow, [], Token);

        Assert.True(marked.Value);
        Assert.Empty((await store.ListUnscannedAsync(Token)).Value);
        Assert.Equal($"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + TimeSpan.FromMinutes(18))}", await fixture.RowAsync());
    }

    [Fact]
    public async Task RenewingCommitScanStore_WhenTheLeaseWasLost_IsLeaseLost()
    {
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(15);
        await fixture.NewLease().TakeAsync(Token);
        var store = new LeaseRenewingCommitScanStore(new SqliteCommitStore(fixture.Database.Connections), lease);

        var marked = await store.MarkScannedAsync(Sha, fixture.Clock.UtcNow, [], Token);

        Assert.Equal(ErrorCode.LeaseLost, marked.Error.Code);
    }

    [Fact]
    public void CostLine_HasTheWordingOfSpec()
    {
        var line = LearnMessages.CostLine(new LlmUsageTotals(12, 3, new LlmTokenCounts(4500, 1200, 300, 640)));

        Assert.Equal(
            "tenet: LLM usage: 12 call(s) made, 3 answered from the cache; tokens: 4500 input, 1200 cache read, 300 cache write, 640 output.",
            line);
    }

    private static NewLlmUsage Usage(LlmTokenCounts tokens, LlmCallOutcome outcome, bool fromCache) =>
        new("C2", "small-model", tokens, 10, outcome, fromCache, AgentTestDatabase.Now);

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}

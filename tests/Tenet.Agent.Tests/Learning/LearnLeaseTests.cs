using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §9 "One learn at a time" (DECISIONS P2-22, P2-32 (f)): the learn lease lives 15 minutes from when it was
// taken or last renewed; its holder is a new GUID per run; a renewal that finds another holder is LeaseLost.
public sealed class LearnLeaseTests : IAsyncLifetime
{
    private static readonly TimeSpan Fifteen = TimeSpan.FromMinutes(15);

    private LeaseFixture fixture = null!;

    public async ValueTask InitializeAsync() => fixture = await LeaseFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Take_HoldsTheLease_ForFifteenMinutes_UnderANewHolder()
    {
        var first = fixture.NewLease();
        var second = fixture.NewLease();

        Assert.True((await first.TakeAsync(Token)).Value);

        Assert.NotEqual(first.Holder, second.Holder);
        Assert.Matches("^[0-9a-f]{32}$", first.Holder);
        Assert.Equal($"{first.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + Fifteen)}", await fixture.RowAsync());
    }

    [Fact]
    public async Task Take_WhileAnotherRunHoldsALiveLease_IsFalse()
    {
        await fixture.PlantOtherAsync(AgentTestDatabase.Now + TimeSpan.FromMinutes(1));

        Assert.False((await fixture.NewLease().TakeAsync(Token)).Value);
    }

    [Fact]
    public async Task Take_AStaleLease_TakesItOver()
    {
        await fixture.PlantOtherAsync(AgentTestDatabase.Now);

        var lease = fixture.NewLease();
        Assert.True((await lease.TakeAsync(Token)).Value);
        Assert.StartsWith(lease.Holder, await fixture.RowAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Renew_MovesTheExpiry_FifteenMinutesFromNow()
    {
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(10);

        Assert.True((await lease.RenewAsync(Token)).IsSuccess);
        Assert.Equal(
            $"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + TimeSpan.FromMinutes(25))}", await fixture.RowAsync());
    }

    [Fact]
    public async Task Renew_AfterAnotherRunTookTheLeaseOver_IsLeaseLost()
    {
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);
        fixture.Clock.UtcNow = AgentTestDatabase.Now + Fifteen;
        Assert.True((await fixture.NewLease().TakeAsync(Token)).Value);

        var renewed = await lease.RenewAsync(Token);

        Assert.Equal(ErrorCode.LeaseLost, renewed.Error.Code);
    }

    [Fact]
    public async Task Release_DeletesTheLease()
    {
        var lease = fixture.NewLease();
        await lease.TakeAsync(Token);

        Assert.True((await lease.ReleaseAsync(Token)).Value);
        Assert.Null(await fixture.RowAsync());
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}

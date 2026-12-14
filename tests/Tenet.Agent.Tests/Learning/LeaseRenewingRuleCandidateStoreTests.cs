using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §9 "Rule generation in learn", DECISIONS P3-7 (f): the learn lease is renewed after each stored candidate
// (R-PAT-7, as P2-32 (f)); a lost lease stops the run; reads and transitions pass through without renewing.
public sealed class LeaseRenewingRuleCandidateStoreTests : IAsyncLifetime
{
    private LeaseFixture fixture = null!;

    public async ValueTask InitializeAsync() => fixture = await LeaseFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Add_AfterAStoredCandidate_RenewsTheLease()
    {
        var lease = await TakenLeaseAsync();
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(4);
        var inner = new FakeCandidateStore { Added = Result<long?>.Success(7) };

        var added = await new LeaseRenewingRuleCandidateStore(inner, lease).AddAsync(CandidateFakes.Candidate(fixture.Database.Redactor, 1, "a"), Token);

        Assert.Equal(7, added.Value);
        Assert.Equal($"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + TimeSpan.FromMinutes(19))}", await fixture.RowAsync());
    }

    [Fact]
    public async Task Add_WhenTheLeaseWasLost_KeepsTheCandidate_AndIsLeaseLost()
    {
        var lease = await TakenLeaseAsync();
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(15);
        await fixture.NewLease().TakeAsync(Token);
        var inner = new FakeCandidateStore { Added = Result<long?>.Success(7) };

        var added = await new LeaseRenewingRuleCandidateStore(inner, lease).AddAsync(CandidateFakes.Candidate(fixture.Database.Redactor, 1, "a"), Token);

        Assert.Equal(ErrorCode.LeaseLost, added.Error.Code);
        Assert.Equal(1, inner.AddCalls);
    }

    [Fact]
    public async Task Add_ThatFails_DoesNotRenew()
    {
        var lease = await TakenLeaseAsync();
        fixture.Clock.UtcNow = AgentTestDatabase.Now + TimeSpan.FromMinutes(4);
        var inner = new FakeCandidateStore { Added = Result<long?>.Failure(new Error(ErrorCode.RuleIdInUse, "in use")) };

        var added = await new LeaseRenewingRuleCandidateStore(inner, lease).AddAsync(CandidateFakes.Candidate(fixture.Database.Redactor, 1, "a"), Token);

        Assert.Equal(ErrorCode.RuleIdInUse, added.Error.Code);
        Assert.Equal($"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + LearnLease.Duration)}", await fixture.RowAsync());
    }

    [Fact]
    public async Task ReadsAndTransitions_PassThrough()
    {
        var lease = await TakenLeaseAsync();
        var inner = new FakeCandidateStore();
        var store = new LeaseRenewingRuleCandidateStore(inner, lease);

        Assert.Null((await store.GetAsync(3, Token)).Value);
        Assert.Empty((await store.ListProposedAsync(Token)).Value);
        Assert.False((await store.TransitionAsync(3, RuleCandidateStatus.Rejected, Token)).Value);
        Assert.True((await store.UpdateBacktestAsync(3, fixture.Database.Redactor.Redact("{}"), Token)).Value);
        var redact = fixture.Database.Redactor;
        var edit = new CandidateRuleUpdate(redact.Redact("s"), redact.Redact("r"), [], redact.Redact("{}"), redact.Redact("m"), redact.Redact("{}"));
        Assert.True((await store.UpdateRuleAsync(3, edit, Token)).Value);
        Assert.Equal(5, inner.OtherCalls);
        Assert.Equal($"{lease.Holder}|{LeaseFixture.Stored(AgentTestDatabase.Now + LearnLease.Duration)}", await fixture.RowAsync());
    }

    private async Task<LearnLease> TakenLeaseAsync()
    {
        var lease = fixture.NewLease();
        Assert.True((await lease.TakeAsync(Token)).Value);
        return lease;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeCandidateStore : IRuleCandidateStore
    {
        public Result<long?> Added { get; set; } = Result<long?>.Success(1);

        public int AddCalls { get; private set; }

        public int OtherCalls { get; private set; }

        public Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken)
        {
            AddCalls++;
            return Task.FromResult(Added);
        }

        public Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken)
        {
            OtherCalls++;
            return Task.FromResult(Result<RuleCandidate?>.Success(null));
        }

        public Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken)
        {
            OtherCalls++;
            return Task.FromResult(Result<IReadOnlyList<RuleCandidate>>.Success([]));
        }

        public Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken)
        {
            OtherCalls++;
            return Task.FromResult(Result<bool>.Success(false));
        }

        public Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken)
        {
            OtherCalls++;
            return Task.FromResult(Result<bool>.Success(true));
        }

        public Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken)
        {
            OtherCalls++;
            return Task.FromResult(Result<bool>.Success(true));
        }
    }
}

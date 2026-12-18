using System.Text.Json;
using Tenet.Agent.Backtests;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Backtests;

// `tenet backtest <candidate-id>` (SPEC.md §7.6; DECISIONS P3-6b): a proposed candidate's check is rebuilt from its stored
// fields, backtested without an LLM call, and the new evidence, unlabelled, replaces the stored one.
public sealed class CandidateBacktestServiceTests
{
    private const string CheckBody = """{"pattern":"console.log($$$)"}""";

    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR08_AProposedCandidate_IsBacktestedFromItsStoredFields_AndItsEvidenceIsStored()
    {
        var store = new FakeCandidates(Candidate(RuleCandidateStatus.Proposed));
        var parser = new RecordingParser();
        var backtester = new FakeBacktester();

        var result = await Service(store, backtester, parser).RunAsync(7, Token);

        Assert.True(result.IsSuccess);
        Assert.Same(FakeBacktester.Evidence, result.Value);
        var parsed = Assert.Single(parser.Parsed);
        Assert.Equal(
            ("no-console", "No console.", "Logs go through the logger.", "typescript", "src/**", CheckBody, "Use the logger."),
            (parsed.RuleId, parsed.Summary, parsed.Rationale, parsed.Language, Assert.Single(parsed.Files), parsed.RuleYaml, parsed.Message));
        Assert.Same(parser.Check, Assert.Single(backtester.Rules));
        var (id, json) = Assert.Single(store.Updates);
        Assert.Equal(7, id);
        Assert.Equal(BacktestEvidenceJson.Serialize(FakeBacktester.Evidence, Redactor).Value, json);
    }

    // P3-6b (a): the new evidence is stored as the backtester returns it, with no label; no LLM call is made.
    [Fact]
    public async Task FR08_TheStoredEvidence_HasNoLabels()
    {
        var store = new FakeCandidates(Candidate(RuleCandidateStatus.Proposed));
        var evidence = BacktestEvidence.Create(new BacktestWindow(1, 200, false, 0, 0), [], [new CurrentHit("src/a.ts", 3, null)]);

        await Service(store, new FakeBacktester(evidence: evidence)).RunAsync(7, Token);

        using var stored = JsonDocument.Parse(Assert.Single(store.Updates).Json);
        Assert.Equal(JsonValueKind.Null, stored.RootElement.GetProperty("current_hits")[0].GetProperty("label").ValueKind);
    }

    [Fact]
    public async Task FR08_AnUnknownCandidate_IsFileNotFound_AndNothingIsBacktested()
    {
        var backtester = new FakeBacktester();

        var result = await Service(new FakeCandidates(null), backtester).RunAsync(7, Token);

        Assert.Equal(ErrorCode.FileNotFound, result.Error.Code);
        Assert.Equal("no candidate has this id.", result.Error.Message);
        Assert.Empty(backtester.Rules);
    }

    [Theory]
    [InlineData(RuleCandidateStatus.Approved, "candidate 7 is approved: use its rule id (tenet backtest no-console).")]
    [InlineData(RuleCandidateStatus.Rejected, "candidate 7 is rejected: only a proposed candidate is backtested.")]
    public async Task FR08_ADecidedCandidate_IsTransitionNotAllowed_AndNothingIsBacktestedOrStored(RuleCandidateStatus status, string message)
    {
        var store = new FakeCandidates(Candidate(status));
        var backtester = new FakeBacktester();

        var result = await Service(store, backtester).RunAsync(7, Token);

        Assert.Equal(new Error(ErrorCode.TransitionNotAllowed, message), result.Error);
        Assert.Empty(backtester.Rules);
        Assert.Empty(store.Updates);
    }

    // A stored check that no longer passes the field checks is a setup error, like a rule file that does not load.
    [Fact]
    public async Task FR08_AStoredCheckThatDoesNotParse_IsAConfigError_AndNothingIsStored()
    {
        var store = new FakeCandidates(Candidate(RuleCandidateStatus.Proposed));
        var parser = new RecordingParser(new Error(ErrorCode.RuleInvalid, "the generated rule: a field breaks SPEC.md §5.3."));
        var backtester = new FakeBacktester();

        var result = await Service(store, backtester, parser).RunAsync(7, Token);

        Assert.Equal(new Error(ErrorCode.ConfigInvalid, "candidate 7: the generated rule: a field breaks SPEC.md §5.3."), result.Error);
        Assert.Empty(backtester.Rules);
        Assert.Empty(store.Updates);
    }

    [Fact]
    public async Task FR08_ABacktestFailure_IsReturnedAsItIs_AndNothingIsStored()
    {
        var store = new FakeCandidates(Candidate(RuleCandidateStatus.Proposed));
        var failure = new Error(ErrorCode.GitFailed, "git log failed.");

        var result = await Service(store, new FakeBacktester(failure)).RunAsync(7, Token);

        Assert.Equal(failure, result.Error);
        Assert.Empty(store.Updates);
    }

    // The store re-reads the status in its transaction: a candidate decided meanwhile is refused there.
    [Fact]
    public async Task FR08_AStoreFailure_IsReturnedAsItIs()
    {
        var refused = new Error(ErrorCode.TransitionNotAllowed, "Only a proposed rule candidate's backtest can be replaced. Nothing was stored.");
        var store = new FakeCandidates(Candidate(RuleCandidateStatus.Proposed), Result<bool>.Failure(refused));

        var result = await Service(store, new FakeBacktester()).RunAsync(7, Token);

        Assert.Equal(refused, result.Error);
    }

    // The store finds no candidate with the id in its transaction: the id names no candidate.
    [Fact]
    public async Task FR08_ACandidateTheStoreNoLongerHas_IsFileNotFound()
    {
        var store = new FakeCandidates(Candidate(RuleCandidateStatus.Proposed), Result<bool>.Success(false));

        var result = await Service(store, new FakeBacktester()).RunAsync(7, Token);

        Assert.Equal(CandidateBacktestService.Unknown, result.Error);
    }

    private static CandidateBacktestService Service(FakeCandidates store, FakeBacktester backtester, RecordingParser? parser = null) =>
        new(store, parser ?? new RecordingParser(), backtester, Redactor);

    private static RuleCandidate Candidate(RuleCandidateStatus status) => new(
        7, RuleCandidateOrigin.Words, null, "no-console", "No console.", "Logs go through the logger.", "typescript", ["src/**"], "ast-grep",
        CheckBody, null, null, "Use the logger.", [], null, null, """{"version":1}""", status);

    private sealed class FakeCandidates(RuleCandidate? candidate, Result<bool>? update = null) : IRuleCandidateStore
    {
        public List<(long Id, string Json)> Updates { get; } = [];

        public Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken) =>
            Task.FromResult(Result<RuleCandidate?>.Success(candidate?.Id == id ? candidate : null));

        public Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken)
        {
            Updates.Add((id, backtestJson.Value));
            return Task.FromResult(update ?? Result<bool>.Success(true));
        }

        public Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest stores no new candidate.");

        public Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest lists no candidates.");

        public Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("tenet backtest never approves or rejects (AGENTS.md rule 12).");
    }

    private sealed class RecordingParser(Error? failure = null) : ICandidateRuleParser
    {
        public RuleCheck Check { get; } = MakeCheck();

        public List<CandidateRuleText> Parsed { get; } = [];

        public Result<RuleCheck> Parse(CandidateRuleText candidate)
        {
            Parsed.Add(candidate);
            return failure is null ? Result<RuleCheck>.Success(Check) : Result<RuleCheck>.Failure(failure);
        }

        private static RuleCheck MakeCheck()
        {
            using var document = JsonDocument.Parse(CheckBody);
            return new RuleCheck("no-console", "typescript", ["src/**"], document.RootElement.Clone());
        }
    }

    private sealed class FakeBacktester(Error? failure = null, BacktestEvidence? evidence = null) : IBacktester
    {
        public static BacktestEvidence Evidence { get; } = BacktestEvidence.Create(new BacktestWindow(0, 200, false, 0, 0), [], []);

        public List<RuleCheck> Rules { get; } = [];

        public Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            Rules.Add(rule);
            return Task.FromResult(failure is null ? Result<BacktestEvidence>.Success(evidence ?? Evidence) : Result<BacktestEvidence>.Failure(failure));
        }
    }
}

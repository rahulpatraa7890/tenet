using System.Text.Json;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Learning;

/// <summary>
/// Fakes of the steps of rule generation in <c>tenet learn</c> (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7):
/// each records what it was asked, in one shared list of steps, so a test sees the order.
/// </summary>
internal static class CandidateFakes
{
    public static readonly BacktestEvidence Evidence = BacktestEvidence.Create(
        new BacktestWindow(4, 200, false, 0, 0),
        [new PastCatch("a1b2c3d4e5f60718293a4b5c6d7e8f9012345678", "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678", "src/a.ts", 3)],
        [new CurrentHit("src/b.ts", 7, null)]);

    public static NewRuleCandidate Candidate(IRedactor redactor, long clusterId, string ruleId) =>
        NewRuleCandidate.Learned(clusterId, Rule(redactor, ruleId).Candidate, redactor.Redact("{}"));

    public static GeneratedRule Rule(IRedactor redactor, string ruleId) => new(
        new NewCandidateRule(
            ruleId,
            redactor.Redact("Summary of " + ruleId + "."),
            redactor.Redact("Why."),
            "typescript",
            [redactor.Redact("**/*.ts")],
            redactor.Redact("{\"pattern\":\"var $A = $B\"}"),
            null,
            null,
            redactor.Redact("Use const.")),
        new RuleCheck(ruleId, "typescript", ["**/*.ts"], JsonDocument.Parse("{\"pattern\":\"var $A = $B\"}").RootElement.Clone()));

    public static Cluster Proposed(long id) =>
        new(id, "Use const.", "typescript", ClusterStatus.Proposed, null, 3, new DateTimeOffset(2026, 12, 10, 11, 0, 0, TimeSpan.Zero));

    public static RuleCandidate StoredProposed(long id, string ruleId) => new(
        id, RuleCandidateOrigin.Learned, 99, ruleId, "s", "r", "typescript", ["**/*.ts"], "ast-grep", "{}", null, null, "m", [], null, null, "{}",
        RuleCandidateStatus.Proposed);

    internal sealed class Clusters(List<string> steps) : IClusterStore
    {
        public Result<IReadOnlyList<Cluster>> Awaiting { get; set; } = Result<IReadOnlyList<Cluster>>.Success([]);

        public Task<Result<IReadOnlyList<Cluster>>> ListAwaitingGenerationAsync(CancellationToken cancellationToken)
        {
            steps.Add("list");
            return Task.FromResult(Awaiting);
        }

        public Task<Result<long?>> AddAsync(NewCluster cluster, long correctionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ClusterJoin>> AddCorrectionAsync(
            long clusterId, long correctionId, Redacted<string> ruleStatement, int proposalThreshold, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Cluster?>> GetAsync(long id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<IReadOnlyList<Cluster>>> ListForClusteringAsync(Redacted<string> language, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<bool>> CloseNotExpressibleAsync(long clusterId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal sealed class Generator(List<string> steps) : IRuleGenerator
    {
        public Dictionary<long, Result<RuleGeneration>> Results { get; } = [];

        public Task<Result<RuleGeneration>> GenerateAsync(long clusterId, CancellationToken cancellationToken)
        {
            steps.Add($"generate {clusterId}");
            return Task.FromResult(Results[clusterId]);
        }
    }

    internal sealed class Backtester(List<string> steps) : IBacktester
    {
        public Result<BacktestEvidence> Result { get; set; } = Result<BacktestEvidence>.Success(Evidence);

        public Func<Task>? OnRun { get; set; }

        public async Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            steps.Add($"backtest {rule.RuleId}");
            if (OnRun is not null)
            {
                await OnRun();
            }

            return Result;
        }
    }

    internal sealed class Judge(List<string> steps) : IBacktestJudge
    {
        public static readonly HitLabel Label = new(true, "It is a var.");

        public Error? Failure { get; set; }

        public Task<Result<BacktestEvidence>> LabelAsync(BacktestEvidence evidence, string summary, CancellationToken cancellationToken)
        {
            steps.Add($"label {summary}");
            return Task.FromResult(Failure is { } failure
                ? Result<BacktestEvidence>.Failure(failure)
                : Result<BacktestEvidence>.Success(evidence with { CurrentHits = [.. evidence.CurrentHits.Select(hit => hit with { Label = Label })] }));
        }
    }

    internal sealed class Candidates(List<string> steps) : IRuleCandidateStore
    {
        public List<NewRuleCandidate> Added { get; } = [];

        public List<RuleCandidate> Proposed { get; } = [];

        public Result<long?>? AddResult { get; set; }

        public Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken)
        {
            steps.Add($"store {candidate.ClusterId} {candidate.Rule.RuleId}");
            if (AddResult is { } result)
            {
                return Task.FromResult(result);
            }

            Added.Add(candidate);
            return Task.FromResult(Result<long?>.Success(Added.Count));
        }

        public Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<RuleCandidate>>.Success(
                [.. Proposed, .. Added.Select((added, index) => StoredProposed(index + 1, added.Rule.RuleId))]));

        public Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal sealed class RuleFiles : IRuleFileStore
    {
        public Result<RuleFileSet> Set { get; set; } = Result<RuleFileSet>.Success(new RuleFileSet([], []));

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(Set);

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

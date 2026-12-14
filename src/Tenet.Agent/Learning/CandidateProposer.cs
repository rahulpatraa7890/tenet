using Microsoft.Extensions.Logging;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// Rule generation in one <c>tenet learn</c> run (SPEC.md §9 "Rule generation in learn", §7.5, §7.6; FR-7, FR-8;
/// DECISIONS P3-7). Every proposed cluster without a candidate, oldest first, runs generate → backtest → C5 labels →
/// store, one cluster at a time. <c>not_expressible</c> is counted and the run goes on; a cluster with no invalid example
/// is logged and skipped; a used-up call budget stops generation cleanly (R-LLM-6); any other failure stops it, keeping
/// the candidates already stored. A rule id in use by a rule file or a proposed candidate gets the first free suffix
/// (<see cref="UniqueRuleId"/>). The lease is renewed before each backtest. It stores candidates only: it never approves a
/// rule or writes a rule file (AGENTS.md rule 12), and it runs no conflict check (that is <c>tenet review</c>'s, §7.7).
/// </summary>
public sealed partial class CandidateProposer
{
    private readonly IClusterStore clusters;
    private readonly IRuleGenerator generator;
    private readonly IBacktester backtester;
    private readonly IBacktestJudge judge;
    private readonly IRuleCandidateStore candidates;
    private readonly IRuleFileStore ruleFiles;
    private readonly LearnLease lease;
    private readonly IRedactor redactor;
    private readonly ILogger<CandidateProposer> logger;

    /// <summary>Creates the step; <paramref name="lease"/> is the run's lease, already taken.</summary>
    public CandidateProposer(
        IClusterStore clusters,
        IRuleGenerator generator,
        IBacktester backtester,
        IBacktestJudge judge,
        IRuleCandidateStore candidates,
        IRuleFileStore ruleFiles,
        LearnLease lease,
        IRedactor redactor,
        ILogger<CandidateProposer> logger)
    {
        ArgumentNullException.ThrowIfNull(clusters);
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(backtester);
        ArgumentNullException.ThrowIfNull(judge);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(logger);
        this.clusters = clusters;
        this.generator = generator;
        this.backtester = backtester;
        this.judge = judge;
        this.candidates = candidates;
        this.ruleFiles = ruleFiles;
        this.lease = lease;
        this.redactor = redactor;
        this.logger = logger;
    }

    /// <summary>Generates, backtests and stores a candidate for every cluster awaiting one.</summary>
    public async Task<Result<CandidateRun>> ProposeAsync(CancellationToken cancellationToken)
    {
        var awaiting = await clusters.ListAwaitingGenerationAsync(cancellationToken).ConfigureAwait(false);
        if (!awaiting.IsSuccess)
        {
            return Result<CandidateRun>.Failure(awaiting.Error);
        }

        var proposed = 0;
        var notExpressible = 0;
        foreach (var cluster in awaiting.Value)
        {
            var generated = await generator.GenerateAsync(cluster.Id, cancellationToken).ConfigureAwait(false);
            if (!generated.IsSuccess)
            {
                if (generated.Error.Code == ErrorCode.NoInvalidExample)
                {
                    NoInvalidExampleSkipped(logger, cluster.Id);
                    continue;
                }

                // R-LLM-6: a used-up budget is a clean stop; the candidates stored so far are kept.
                return generated.Error.Code == ErrorCode.LlmBudgetUsedUp
                    ? Result<CandidateRun>.Success(new CandidateRun(proposed, notExpressible, BudgetUsedUp: true))
                    : StoppedAt(cluster.Id, generated.Error, proposed);
            }

            if (generated.Value.Rule is not { } rule)
            {
                notExpressible++;
                continue;
            }

            var stored = await ProposeRuleAsync(cluster.Id, rule, cancellationToken).ConfigureAwait(false);
            if (!stored.IsSuccess)
            {
                return StoppedAt(cluster.Id, stored.Error, proposed);
            }

            if (stored.Value)
            {
                proposed++;
            }
        }

        return Result<CandidateRun>.Success(new CandidateRun(proposed, notExpressible, BudgetUsedUp: false));
    }

    // DECISIONS P3-7 (b): the run stops; the log names the cluster it stopped at, which stays proposed and comes first
    // again next run, and how many candidates were already stored (kept).
    private Result<CandidateRun> StoppedAt(long clusterId, Error error, int stored)
    {
        GenerationStopped(logger, clusterId, error.Message, stored);
        return Result<CandidateRun>.Failure(error);
    }

    // Backtest, label and store one generated rule; true when its candidate was stored.
    private async Task<Result<bool>> ProposeRuleAsync(long clusterId, GeneratedRule rule, CancellationToken cancellationToken)
    {
        var ruleId = await FreeRuleIdAsync(rule.Candidate.RuleId, cancellationToken).ConfigureAwait(false);
        if (!ruleId.IsSuccess)
        {
            return Result<bool>.Failure(ruleId.Error);
        }

        if (!string.Equals(ruleId.Value, rule.Candidate.RuleId, StringComparison.Ordinal))
        {
            RuleIdInUse(logger, clusterId, rule.Candidate.RuleId, ruleId.Value);
        }

        // DECISIONS P3-7 (f): one backtest has no LLM call and may take long, so the lease is renewed before it.
        var renewed = await lease.RenewAsync(cancellationToken).ConfigureAwait(false);
        if (!renewed.IsSuccess)
        {
            return Result<bool>.Failure(renewed.Error);
        }

        var evidence = await backtester.RunAsync(rule.Check with { RuleId = ruleId.Value }, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return Result<bool>.Failure(evidence.Error);
        }

        var labelled = await judge.LabelAsync(evidence.Value, rule.Candidate.Summary.Value, cancellationToken).ConfigureAwait(false);
        if (!labelled.IsSuccess)
        {
            return Result<bool>.Failure(labelled.Error);
        }

        var candidate = NewRuleCandidate.Learned(
            clusterId, rule.Candidate with { RuleId = ruleId.Value }, BacktestEvidenceJson.Serialize(labelled.Value, redactor));
        var added = await candidates.AddAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (!added.IsSuccess)
        {
            return Result<bool>.Failure(added.Error);
        }

        if (added.Value is null)
        {
            NotStored(logger, clusterId);
            return Result<bool>.Success(false);
        }

        return Result<bool>.Success(true);
    }

    // DECISIONS P3-7 (c): the ids of the rule files (those that load and those that do not but have a valid name) and of
    // the proposed candidates, read again for each cluster.
    private async Task<Result<string>> FreeRuleIdAsync(string ruleId, CancellationToken cancellationToken)
    {
        var files = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!files.IsSuccess)
        {
            return Result<string>.Failure(files.Error);
        }

        var proposedCandidates = await candidates.ListProposedAsync(cancellationToken).ConfigureAwait(false);
        if (!proposedCandidates.IsSuccess)
        {
            return Result<string>.Failure(proposedCandidates.Error);
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);
        taken.UnionWith(files.Value.Rules.Select(file => file.Id));
        taken.UnionWith(files.Value.Failures.Select(failure => failure.RuleId).OfType<string>());
        taken.UnionWith(proposedCandidates.Value.Select(candidate => candidate.RuleId));
        return Result<string>.Success(UniqueRuleId.Choose(ruleId, taken));
    }

    [LoggerMessage(EventId = 86, Level = LogLevel.Information,
        Message = "tenet learn skipped cluster {ClusterId}: it has no invalid example to check a rule against; it stays proposed.")]
    private static partial void NoInvalidExampleSkipped(ILogger logger, long clusterId);

    [LoggerMessage(EventId = 87, Level = LogLevel.Information,
        Message = "tenet learn: the rule id {RuleId} of cluster {ClusterId} is in use; its candidate uses {UniqueId}.")]
    private static partial void RuleIdInUse(ILogger logger, long clusterId, string ruleId, string uniqueId);

    [LoggerMessage(EventId = 88, Level = LogLevel.Warning,
        Message = "tenet learn: the candidate of cluster {ClusterId} was not stored: the cluster is no longer proposed or already has a candidate.")]
    private static partial void NotStored(ILogger logger, long clusterId);

    [LoggerMessage(EventId = 89, Level = LogLevel.Error,
        Message = "tenet learn: rule generation stopped at cluster {ClusterId}: {Reason}. {Stored} candidate(s) stored before it are kept; the cluster stays proposed and is tried first next run.")]
    private static partial void GenerationStopped(ILogger logger, long clusterId, string reason, int stored);
}

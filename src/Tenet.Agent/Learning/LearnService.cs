using Microsoft.Extensions.Logging;
using Tenet.Core.Corrections;
using Tenet.Core.Results;

namespace Tenet.Agent.Learning;

/// <summary>
/// One <c>tenet learn</c> run, find and cluster (SPEC.md §9 "Run order and output", "One learn at a time"; DECISIONS
/// P2-22, P2-23, P2-31, P2-32): it takes the learn lease, then runs the silent detector, the chat detector and
/// clustering, in that order, and deletes the lease at the end. A used-up call budget stops it cleanly; any other
/// failure stops it, keeping the work done; refused corrections let clustering finish. It never approves a rule or
/// raises a mode (AGENTS.md rule 12). The caller checks <c>llm.provider: none</c> before building it.
/// </summary>
public sealed partial class LearnService
{
    private readonly LearnLease lease;
    private readonly ICorrectionDetector silent;
    private readonly ICorrectionDetector chat;
    private readonly IClusterer clusterer;
    private readonly LlmUsageTally usage;
    private readonly ILogger<LearnService> logger;

    /// <summary>
    /// Creates the run; <paramref name="usage"/> is the tally that the run's LLM calls write through, read for the cost
    /// line.
    /// </summary>
    public LearnService(
        LearnLease lease,
        ICorrectionDetector silent,
        ICorrectionDetector chat,
        IClusterer clusterer,
        LlmUsageTally usage,
        ILogger<LearnService> logger)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(silent);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(clusterer);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(logger);
        this.lease = lease;
        this.silent = silent;
        this.chat = chat;
        this.clusterer = clusterer;
        this.usage = usage;
        this.logger = logger;
    }

    /// <summary>Runs learn once; every expected failure is in the returned <see cref="LearnRun"/>.</summary>
    public async Task<LearnRun> RunAsync(CancellationToken cancellationToken)
    {
        var taken = await lease.TakeAsync(cancellationToken).ConfigureAwait(false);
        if (!taken.IsSuccess)
        {
            Stopped(logger, taken.Error.Message);
            return Empty(LearnOutcome.Failed, tookLease: false, taken.Error);
        }

        if (!taken.Value)
        {
            AlreadyRunningLogged(logger);
            return Empty(LearnOutcome.AlreadyRunning, tookLease: false, failure: null);
        }

        LearnRun run;
        try
        {
            run = await StepsAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The lease is deleted however the run ends; a lease that cannot be deleted expires on its own.
            var released = await lease.ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
            if (!released.IsSuccess)
            {
                LeaseNotReleased(logger, released.Error.Message);
            }
        }

        if (run.Failure is { } failure)
        {
            Stopped(logger, failure.Message);
        }
        else
        {
            SummaryLogged(logger, LearnMessages.Summary(run));
        }

        CostLogged(logger, LearnMessages.CostLine(run.Usage));
        return run;
    }

    private async Task<LearnRun> StepsAsync(CancellationToken cancellationToken)
    {
        var found = await silent.DetectAsync(cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Stop(found.Error, silentFound: 0, chatFound: 0);
        }

        var silentFound = found.Value;
        found = await chat.DetectAsync(cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Stop(found.Error, silentFound, chatFound: 0);
        }

        var chatFound = found.Value;
        var clustered = await clusterer.AssignUnclusteredAsync(cancellationToken).ConfigureAwait(false);
        if (!clustered.IsSuccess)
        {
            return Stop(clustered.Error, silentFound, chatFound);
        }

        var run = clustered.Value;
        return new LearnRun(
            run.BudgetUsedUp ? LearnOutcome.BudgetUsedUp : LearnOutcome.Done,
            TookLease: true,
            silentFound,
            chatFound,
            run.Clustered,
            run.Proposed,
            run.Refused,
            Failure: null,
            usage.Totals);
    }

    // R-LLM-6: a used-up budget is a clean stop, not a failure.
    private LearnRun Stop(Error error, int silentFound, int chatFound) => error.Code == ErrorCode.LlmBudgetUsedUp
        ? new LearnRun(LearnOutcome.BudgetUsedUp, true, silentFound, chatFound, 0, 0, 0, null, usage.Totals)
        : new LearnRun(LearnOutcome.Failed, true, silentFound, chatFound, 0, 0, 0, error, usage.Totals);

    private LearnRun Empty(LearnOutcome outcome, bool tookLease, Error? failure) =>
        new(outcome, tookLease, 0, 0, 0, 0, 0, failure, usage.Totals);

    [LoggerMessage(EventId = 80, Level = LogLevel.Information,
        Message = "tenet learn is already running in this repository (its lease is held and live); this run did nothing.")]
    private static partial void AlreadyRunningLogged(ILogger logger);

    [LoggerMessage(EventId = 81, Level = LogLevel.Warning, Message = "tenet learn stopped: {Reason}")]
    private static partial void Stopped(ILogger logger, string reason);

    [LoggerMessage(EventId = 82, Level = LogLevel.Information, Message = "{Summary}")]
    private static partial void SummaryLogged(ILogger logger, string summary);

    [LoggerMessage(EventId = 83, Level = LogLevel.Information, Message = "{CostLine}")]
    private static partial void CostLogged(ILogger logger, string costLine);

    [LoggerMessage(EventId = 84, Level = LogLevel.Warning, Message = "tenet learn could not delete its lease ({Reason}); it expires on its own.")]
    private static partial void LeaseNotReleased(ILogger logger, string reason);
}

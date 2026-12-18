using Microsoft.Extensions.Logging;
using Tenet.Agent.Generation;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// One <c>tenet learn --rule</c> run (SPEC.md §7.17; FR-22; DECISIONS P3-11): it takes the learn lease, asks C6 for the
/// examples, waits for the developer's confirmation, generates and validates the check (§7.5), backtests it with C5
/// labels (§7.6) and stores a candidate with origin words, which is reviewed like any other (§7.7). Nothing is stored
/// before the confirmation; a cancel, a used-up budget, no rule or any failure stores nothing. The lease is deleted at
/// the end. It never approves a rule or raises a mode (AGENTS.md rule 12).
/// </summary>
public sealed partial class WordsRuleService
{
    private readonly LearnLease lease;
    private readonly IRuleExampleWriter writer;
    private readonly IExampleConfirmation confirmation;
    private readonly IWordsRuleGenerator generator;
    private readonly IBacktester backtester;
    private readonly IBacktestJudge judge;
    private readonly IRuleCandidateStore candidates;
    private readonly IRedactor redactor;
    private readonly ICandidateRuleParser parser;
    private readonly LlmUsageTally usage;
    private readonly ILogger<WordsRuleService> logger;
    private readonly int maxCorrectionLines;

    /// <summary>
    /// Creates the run; <paramref name="usage"/> is the tally the run's LLM calls write through, and
    /// <paramref name="maxCorrectionLines"/> the repo config's <c>learning.max_correction_lines</c>.
    /// </summary>
    public WordsRuleService(
        LearnLease lease,
        IRuleExampleWriter writer,
        IExampleConfirmation confirmation,
        IWordsRuleGenerator generator,
        IBacktester backtester,
        IBacktestJudge judge,
        IRuleCandidateStore candidates,
        IRedactor redactor,
        ICandidateRuleParser parser,
        LlmUsageTally usage,
        ILogger<WordsRuleService> logger,
        int maxCorrectionLines)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(confirmation);
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(backtester);
        ArgumentNullException.ThrowIfNull(judge);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCorrectionLines, 1);
        this.lease = lease;
        this.writer = writer;
        this.confirmation = confirmation;
        this.generator = generator;
        this.backtester = backtester;
        this.judge = judge;
        this.candidates = candidates;
        this.redactor = redactor;
        this.parser = parser;
        this.usage = usage;
        this.logger = logger;
        this.maxCorrectionLines = maxCorrectionLines;
    }

    /// <summary>Runs <paramref name="request"/> once; every expected failure is in the returned <see cref="WordsRuleRun"/>.</summary>
    public async Task<WordsRuleRun> RunAsync(WordsRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var taken = await lease.TakeAsync(cancellationToken).ConfigureAwait(false);
        if (!taken.IsSuccess)
        {
            Stopped(logger, taken.Error.Message);
            return Ended(WordsRuleOutcome.Failed, tookLease: false, failure: taken.Error);
        }

        if (!taken.Value)
        {
            AlreadyRunningLogged(logger);
            return Ended(WordsRuleOutcome.AlreadyRunning, tookLease: false);
        }

        WordsRuleRun run;
        try
        {
            run = await StepsAsync(request, cancellationToken).ConfigureAwait(false);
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

        CostLogged(logger, LearnMessages.CostLine(run.Usage));
        return run;
    }

    private async Task<WordsRuleRun> StepsAsync(WordsRuleRequest request, CancellationToken cancellationToken)
    {
        var proposed = await writer.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!proposed.IsSuccess)
        {
            return Stop(proposed.Error);
        }

        // SPEC.md §7.17 step 3: nothing is stored before the developer confirms.
        var confirmed = await confirmation.ConfirmAsync(request.Statement, proposed.Value, cancellationToken).ConfigureAwait(false);
        if (!confirmed.IsSuccess)
        {
            return Stop(confirmed.Error);
        }

        if (confirmed.Value is not { } examples)
        {
            return Ended(WordsRuleOutcome.Cancelled, tookLease: true);
        }

        // DECISIONS P3-11 (p): an edit can leave the examples incomplete or over their limits.
        if (!WordsExampleLimits.AreComplete(examples, maxCorrectionLines))
        {
            return Stop(new Error(
                ErrorCode.ExampleInvalid,
                "the confirmed examples need at least one invalid and one valid example, each not blank and within the snippet limits; nothing was stored."));
        }

        // DECISIONS P3-11 (t): the confirmed language and globs are checked again as C6's own output is.
        if (!C6Call.IsValidScope(examples.Language, [.. examples.Files.Select(glob => glob.Value)], parser))
        {
            return Stop(new Error(
                ErrorCode.ExampleInvalid,
                "the confirmed language must be a canonical ast-grep name and the globs valid file globs (SPEC.md §5.3); nothing was stored."));
        }

        var generated = await generator.GenerateAsync(request.Statement, examples, cancellationToken).ConfigureAwait(false);
        if (!generated.IsSuccess)
        {
            return Stop(generated.Error);
        }

        if (generated.Value.Rule is not { } rule)
        {
            NotExpressibleLogged(logger, generated.Value.Reason ?? string.Empty);
            return Ended(WordsRuleOutcome.NotExpressible, tookLease: true, reason: generated.Value.Reason);
        }

        return await StoreAsync(rule, examples, cancellationToken).ConfigureAwait(false);
    }

    // SPEC.md §7.6, §7.17 step 4 and 5: backtest, C5 labels, then the candidate with origin words.
    private async Task<WordsRuleRun> StoreAsync(GeneratedRule rule, WordsExamples examples, CancellationToken cancellationToken)
    {
        var evidence = await backtester.RunAsync(rule.Check, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return Stop(evidence.Error);
        }

        var labelled = await judge.LabelAsync(evidence.Value, rule.Candidate.Summary.Value, cancellationToken).ConfigureAwait(false);
        if (!labelled.IsSuccess)
        {
            return Stop(labelled.Error);
        }

        var candidate = NewRuleCandidate.Words(rule.Candidate, examples.Examples, BacktestEvidenceJson.Serialize(labelled.Value, redactor));
        var stored = await candidates.AddAsync(candidate, cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Stop(stored.Error);
        }

        return new WordsRuleRun(WordsRuleOutcome.Stored, true, stored.Value, rule.Candidate.RuleId, null, null, usage.Totals);
    }

    // R-LLM-6: a used-up budget is a clean stop, not a failure.
    private WordsRuleRun Stop(Error error) => error.Code == ErrorCode.LlmBudgetUsedUp
        ? Ended(WordsRuleOutcome.BudgetUsedUp, tookLease: true)
        : Ended(WordsRuleOutcome.Failed, tookLease: true, failure: error);

    private WordsRuleRun Ended(WordsRuleOutcome outcome, bool tookLease, string? reason = null, Error? failure = null) =>
        new(outcome, tookLease, null, null, reason, failure, usage.Totals);

    [LoggerMessage(EventId = 86, Level = LogLevel.Information,
        Message = "tenet learn --rule: another tenet learn is running in this repository (its lease is held and live); this run did nothing.")]
    private static partial void AlreadyRunningLogged(ILogger logger);

    [LoggerMessage(EventId = 87, Level = LogLevel.Warning, Message = "tenet learn --rule stopped: {Reason}")]
    private static partial void Stopped(ILogger logger, string reason);

    [LoggerMessage(EventId = 88, Level = LogLevel.Information, Message = "tenet learn --rule found no check for the rule. Last reason: {Reason}")]
    private static partial void NotExpressibleLogged(ILogger logger, string reason);

    [LoggerMessage(EventId = 89, Level = LogLevel.Information, Message = "{CostLine}")]
    private static partial void CostLogged(ILogger logger, string costLine);

    [LoggerMessage(EventId = 90, Level = LogLevel.Warning, Message = "tenet learn --rule could not delete its lease ({Reason}); it expires on its own.")]
    private static partial void LeaseNotReleased(ILogger logger, string reason);
}

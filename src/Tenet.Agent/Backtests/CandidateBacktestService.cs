using System.Globalization;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Backtests;

/// <summary>
/// <c>tenet backtest &lt;candidate-id&gt;</c> (SPEC.md §2, §7.6; DECISIONS P3-6b): loads a proposed candidate, rebuilds its
/// check from the stored fields through <see cref="ICandidateRuleParser"/>, backtests it and stores the new evidence,
/// unlabelled, in place of the old one. It makes no LLM call. An id no candidate has is <see cref="ErrorCode.FileNotFound"/>;
/// an approved or rejected candidate is <see cref="ErrorCode.TransitionNotAllowed"/>; a stored check that no longer passes
/// the field checks is <see cref="ErrorCode.ConfigInvalid"/> with its reason; a backtest or store failure is returned as it is.
/// </summary>
public sealed class CandidateBacktestService
{
    private readonly IRuleCandidateStore candidates;
    private readonly ICandidateRuleParser parser;
    private readonly IBacktester backtester;
    private readonly IRedactor redactor;

    public CandidateBacktestService(IRuleCandidateStore candidates, ICandidateRuleParser parser, IBacktester backtester, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(backtester);
        ArgumentNullException.ThrowIfNull(redactor);
        this.candidates = candidates;
        this.parser = parser;
        this.backtester = backtester;
        this.redactor = redactor;
    }

    /// <summary>The failure of an id that no candidate has.</summary>
    public static Error Unknown { get; } = new(ErrorCode.FileNotFound, "no candidate has this id.");

    /// <summary>The new evidence of candidate <paramref name="candidateId"/>, after it is stored.</summary>
    public async Task<Result<BacktestEvidence>> RunAsync(long candidateId, CancellationToken cancellationToken)
    {
        var loaded = await candidates.GetAsync(candidateId, cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(loaded.Error);
        }

        if (loaded.Value is not { } candidate)
        {
            return Result<BacktestEvidence>.Failure(Unknown);
        }

        if (NotProposed(candidate) is { } refused)
        {
            return Result<BacktestEvidence>.Failure(refused);
        }

        var check = parser.Parse(new CandidateRuleText(
            candidate.RuleId, candidate.Summary, candidate.Rationale, candidate.Language, candidate.Files, candidate.CheckBody, candidate.Message));
        if (!check.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(new Error(ErrorCode.ConfigInvalid, Invariant($"candidate {candidateId}: {check.Error.Message}")));
        }

        var evidence = await backtester.RunAsync(check.Value, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return evidence;
        }

        var stored = await candidates.UpdateBacktestAsync(candidateId, BacktestEvidenceJson.Serialize(evidence.Value, redactor), cancellationToken)
            .ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(stored.Error);
        }

        return stored.Value ? evidence : Result<BacktestEvidence>.Failure(Unknown);
    }

    // DECISIONS P3-6b (b): only a proposed candidate is backtested; an approved one is backtested by its rule id.
    private static Error? NotProposed(RuleCandidate candidate)
    {
        if (candidate.Status == RuleCandidateStatus.Proposed)
        {
            return null;
        }

        return new Error(
            ErrorCode.TransitionNotAllowed,
            candidate.Status == RuleCandidateStatus.Approved
                ? Invariant($"candidate {candidate.Id} is approved: use its rule id (tenet backtest {candidate.RuleId}).")
                : Invariant($"candidate {candidate.Id} is rejected: only a proposed candidate is backtested."));
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

using Tenet.Checks.RuleFiles;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Results;
using Tenet.Core.Time;

namespace Tenet.Agent.Review;

/// <summary>
/// The checks made before any step of an approval runs, in the decided order, and the rule file the approval would write
/// (SPEC.md §7.7; DECISIONS P3-9 (c), (d), (e), (o), (q)): <c>approved_by</c> from git's <c>user.name</c>; no rule file
/// with the candidate's id, loaded or not; backtest evidence that reads; an invalid example; a stored rule that parses as
/// a rule file's check, with its stored fix, which the rule file gets as <c>check.fix</c> (DECISIONS W4-e). A refusal is in
/// Tenet's own words; a git failure is the result's failure.
/// </summary>
public sealed class ApprovalDraft
{
    private const string NoUserName =
        "approval refused: git's user.name is not set, or is not one line of at most 200 characters without control or "
        + "format characters; set it (git config user.name \"Your Name\") and approve again.";

    private readonly IGitClient git;
    private readonly IRuleFileCreation ruleFiles;
    private readonly ICandidateRuleParser parser;
    private readonly IClock clock;
    private readonly RuleMode initialMode;

    /// <summary>A draft that writes new rules in <paramref name="initialMode"/> (the repo config's <c>rules.initial_mode</c>).</summary>
    public ApprovalDraft(IGitClient git, IRuleFileCreation ruleFiles, ICandidateRuleParser parser, IClock clock, RuleMode initialMode)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(clock);
        this.git = git;
        this.ruleFiles = ruleFiles;
        this.parser = parser;
        this.clock = clock;
        this.initialMode = initialMode;
    }

    /// <summary>The rule file for <paramref name="candidate"/>, or the reason approval is refused.</summary>
    internal async Task<Result<Drafted>> DraftAsync(RuleCandidate candidate, ReviewMaterial material, CancellationToken cancellationToken)
    {
        var name = await git.UserNameAsync(cancellationToken).ConfigureAwait(false);
        if (!name.IsSuccess)
        {
            return Result<Drafted>.Failure(name.Error);
        }

        if (name.Value is not { } approvedBy || !ApprovedByName.IsValid(approvedBy))
        {
            return Refused(NoUserName);
        }

        if (await IdInUseAsync(candidate.RuleId, cancellationToken).ConfigureAwait(false) is { } used)
        {
            return Refused(used);
        }

        var evidence = BacktestEvidenceJson.Parse(candidate.BacktestJson);
        if (!evidence.IsSuccess)
        {
            return Refused("approval refused: the candidate's backtest evidence is unreadable, so the rule file's backtest numbers are unknown (SPEC.md §7.6).");
        }

        if (material.Examples.Invalid.Count == 0)
        {
            return Refused("approval refused: the candidate has no invalid example of at most 64 KiB, so its rule cannot be tested (SPEC.md §5.4).");
        }

        var check = parser.Parse(new CandidateRuleText(
            candidate.RuleId, candidate.Summary, candidate.Rationale, candidate.Language, candidate.Files, candidate.CheckBody, candidate.Message,
            candidate.Fix));
        if (!check.IsSuccess)
        {
            return Refused("approval refused: the stored rule does not load as a rule file's check: " + check.Error.Message);
        }

        return Result<Drafted>.Success(new Drafted(
            new RuleFile(
                candidate.RuleId,
                candidate.Summary,
                candidate.Rationale,
                initialMode,
                LearnedFrom.Of(candidate, material.Corrections, approvedBy),
                new RuleBacktest(evidence.Value.PastCatchCount, evidence.Value.CurrentHitCount),
                approvedBy,
                DateOnly.FromDateTime(clock.UtcNow.UtcDateTime),
                check.Value,
                candidate.Fix,
                candidate.Message),
            null));
    }

    // DECISIONS P3-9 (d), (q), (x), (y): a rule file or a rule test file of that id, in any letter case and whether or not
    // it loads, is never overwritten; a folder that cannot be listed refuses too.
    private async Task<string?> IdInUseAsync(string ruleId, CancellationToken cancellationToken)
    {
        var used = await ruleFiles.IdInUseAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (!used.IsSuccess)
        {
            return "approval refused: the rule files cannot be read: " + used.Error.Message;
        }

        return used.Value switch
        {
            RuleIdUse.RuleFile => InUse($"the rule file .tenet/rules/{ruleId}.yml"),
            RuleIdUse.TestFile => InUse($"the rule test file .tenet/rules/tests/{ruleId}.test.yml"),
            _ => null,
        };
    }

    private static string InUse(string file) =>
        $"approval refused: {file} already exists and is never overwritten (a name that differs only in letter case counts); edit or remove the existing file, or reject the candidate.";

    private static Result<Drafted> Refused(string reason) => Result<Drafted>.Success(new Drafted(null, reason));
}

/// <summary>The rule file an approval would write, or the reason it is refused.</summary>
internal sealed record Drafted(RuleFile? Rule, string? Refusal);

using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Review;

/// <summary>A rule listed at the top of <c>tenet review</c>: its health report and its rule file, null when that does not load.</summary>
public sealed record RuleHealthListing(RuleHealthReport Report, RuleFile? Rule);

/// <summary>What a choice in the health listing did, and a note for each later step that did not complete.</summary>
public sealed record RuleHealthOutcome(string Message, IReadOnlyList<string> Notes);

/// <summary>
/// The rule-health part of <c>tenet review</c> (SPEC.md §7.12 step 2; DECISIONS W4-f T4.10-1, T4.10-4, T4.10-5): at the
/// start health is evaluated for every rule that loads, then the rules with a local demotion or poor health are listed.
/// For each the developer can write the demoted mode into the rule file, exactly as <c>tenet rule mode</c> does (the
/// file is saved, the local demotion deleted, the rules index and AGENTS.md block rebuilt; DECISIONS W4-d T4.9 (3), (4)),
/// or clear the local demotion. Both are explicit developer actions (R-SEC-7); writing never raises the file's mode.
/// Makes no LLM call.
/// </summary>
public sealed class RuleHealthReview
{
    private readonly IRuleHealthService health;
    private readonly IRuleHealthStore demotions;
    private readonly IRuleFileStore ruleFiles;
    private readonly ApprovedRulesRefresh refresh;

    public RuleHealthReview(IRuleHealthService health, IRuleHealthStore demotions, IRuleFileStore ruleFiles, ApprovedRulesRefresh refresh)
    {
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(demotions);
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(refresh);
        this.health = health;
        this.demotions = demotions;
        this.ruleFiles = ruleFiles;
        this.refresh = refresh;
    }

    /// <summary>
    /// Evaluates every rule that loads, then lists the rules with a local demotion or poor health, in rule id order. When
    /// the rules folder cannot be read, nothing is evaluated and the stored numbers are still listed.
    /// </summary>
    public async Task<Result<IReadOnlyList<RuleHealthListing>>> ListAsync(CancellationToken cancellationToken)
    {
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RuleFile> rules = loaded.IsSuccess ? loaded.Value.Rules : [];
        var evaluated = await health.EvaluateAsync(rules.ToDictionary(rule => rule.Id, rule => rule.Mode, StringComparer.Ordinal), cancellationToken)
            .ConfigureAwait(false);
        if (!evaluated.IsSuccess)
        {
            return Result<IReadOnlyList<RuleHealthListing>>.Failure(evaluated.Error);
        }

        var reports = await health.ListAsync(cancellationToken).ConfigureAwait(false);
        return reports.IsSuccess
            ? Result<IReadOnlyList<RuleHealthListing>>.Success(
                [.. reports.Value.Select(report => new RuleHealthListing(report, rules.FirstOrDefault(rule => rule.Id == report.RuleId)))])
            : Result<IReadOnlyList<RuleHealthListing>>.Failure(reports.Error);
    }

    /// <summary>
    /// Writes the rule's local demotion into its rule file, as <c>tenet rule mode</c> does, and deletes the demotion. When
    /// the file is already at or below that mode nothing is written and the demotion is deleted. A rule file that does not
    /// load or cannot be written is an outcome and keeps the demotion; the result's failure is a database failure.
    /// </summary>
    public async Task<Result<RuleHealthOutcome>> WriteAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        var stored = await demotions.ListDemotionsAsync(cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<RuleHealthOutcome>.Failure(stored.Error);
        }

        if (stored.Value.FirstOrDefault(demotion => demotion.RuleId == ruleId) is not { } demotion)
        {
            return Done($"{ruleId} has no local demotion to write.");
        }

        var path = RulePath(ruleId);
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Done($"{path} was not written: the rules folder cannot be read: {loaded.Error.Message} The local demotion stays.");
        }

        if (loaded.Value.Rules.FirstOrDefault(rule => rule.Id == ruleId) is not { } file)
        {
            return Done($"{path} does not load, so nothing was written; the local demotion stays. Run tenet rule test {ruleId} for the details.");
        }

        // The lower of the two: a file lowered after the demotion is never raised back to it (R-SEC-7).
        var target = demotion.DemotedTo < file.Mode ? demotion.DemotedTo : file.Mode;
        if (target != file.Mode)
        {
            var saved = await ruleFiles.SaveAsync(file with { Mode = target }, cancellationToken).ConfigureAwait(false);
            if (!saved.IsSuccess)
            {
                return Done($"{path} was not written: {saved.Error.Message} The local demotion stays.");
            }
        }

        var cleared = await demotions.ClearDemotionAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (!cleared.IsSuccess)
        {
            return Result<RuleHealthOutcome>.Failure(cleared.Error);
        }

        if (target == file.Mode)
        {
            return Done($"{ruleId} is already {RuleModes.ToText(target)} in {path}; its local demotion is cleared.");
        }

        var notes = await refresh.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return Result<RuleHealthOutcome>.Success(
            new RuleHealthOutcome($"{ruleId} mode set to {RuleModes.ToText(target)} in {path}; its local demotion is cleared.", notes));
    }

    /// <summary>Deletes the rule's local demotion, so it runs in its rule file's mode again; the failure is a database failure.</summary>
    public async Task<Result<RuleHealthOutcome>> ClearAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        var cleared = await demotions.ClearDemotionAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (!cleared.IsSuccess)
        {
            return Result<RuleHealthOutcome>.Failure(cleared.Error);
        }

        return Done(cleared.Value
            ? $"the local demotion of {ruleId} is cleared; it runs in its rule file's mode again."
            : $"{ruleId} has no local demotion to clear.");
    }

    /// <summary>The repository-relative path of the rule's file (SPEC.md §5.3).</summary>
    public static string RulePath(string ruleId) => $".tenet/rules/{ruleId}.yml";

    private static Result<RuleHealthOutcome> Done(string message) => Result<RuleHealthOutcome>.Success(new RuleHealthOutcome(message, []));
}

using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Sets a rule's mode in its rule file (SPEC.md §2, §4.1, §5.5, §7.12; FR-17; DECISIONS W4-d T4.9 (2)-(4), T4.9-a): the one
/// shared implementation, for <c>tenet rule mode</c> and the <c>w</c> key of <c>tenet review</c>. Every move goes through
/// <see cref="RuleModeLifecycle"/> with the actor given (R-SEC-7). Only <c>mode</c> changes in the rule file;
/// <c>approved_by</c> and <c>approved_at</c> stay. It runs no rule test and no check engine, since the check itself does not
/// change. The rule file is written first; then the rule's local demotion is cleared, the rules index rebuilt and the
/// AGENTS.md block updated, and a failure of any of these is only a note, so setting <c>off</c> works even when the database
/// does not. Setting the mode a rule already has writes nothing, and says so when a local
/// demotion still lowers the rule (DECISIONS T4.9-a2).
/// </summary>
public sealed class RuleModeChange : IRuleModeChange
{
    private readonly IRuleFileStore ruleFiles;
    private readonly IAgentsBlockWriter agents;
    private readonly Func<CancellationToken, Task<Result<RuleModeStores?>>> openDatabase;
    private readonly IRedactor redactor;

    /// <summary>
    /// <paramref name="openDatabase"/> opens the repository's database only after the rule file is written; it gives null
    /// when there is no database yet, which then holds no demotion and no index, and is not created.
    /// </summary>
    public RuleModeChange(
        IRuleFileStore ruleFiles, IAgentsBlockWriter agents, Func<CancellationToken, Task<Result<RuleModeStores?>>> openDatabase, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(openDatabase);
        ArgumentNullException.ThrowIfNull(redactor);
        this.ruleFiles = ruleFiles;
        this.agents = agents;
        this.openDatabase = openDatabase;
        this.redactor = redactor;
    }

    /// <inheritdoc />
    public async Task<Result<RuleModeChangeReport>> SetAsync(string ruleId, RuleMode mode, RuleModeActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Report(RuleModeChangeOutcome.NotLoaded, [], loaded.Error.Message);
        }

        if (loaded.Value.Rules.SingleOrDefault(rule => rule.Id == ruleId) is not { } rule)
        {
            return loaded.Value.Failures.FirstOrDefault(failure => failure.RuleId == ruleId) is { } failure
                ? Report(RuleModeChangeOutcome.NotLoaded, [], failure.Error.Message)
                : Report(RuleModeChangeOutcome.UnknownId, []);
        }

        if (rule.Mode == mode)
        {
            return Report(RuleModeChangeOutcome.AlreadyInMode, await DemotionNotesAsync(rule, cancellationToken).ConfigureAwait(false));
        }

        var moved = RuleModeLifecycle.Transition(rule.Mode, mode, actor);
        if (!moved.IsSuccess)
        {
            return Report(RuleModeChangeOutcome.NotAllowed, [], moved.Error.Message);
        }

        var saved = await ruleFiles.SaveAsync(rule with { Mode = moved.Value }, cancellationToken).ConfigureAwait(false);
        if (!saved.IsSuccess)
        {
            return Result<RuleModeChangeReport>.Failure(saved.Error);
        }

        var notes = new List<string>();
        await UpdateDatabaseAsync(ruleId, notes, cancellationToken).ConfigureAwait(false);
        await UpdateAgentsBlockAsync(notes, cancellationToken).ConfigureAwait(false);
        return Report(RuleModeChangeOutcome.Changed, notes);
    }

    private static Result<RuleModeChangeReport> Report(RuleModeChangeOutcome outcome, IReadOnlyList<string> notes, string? problem = null) =>
        Result<RuleModeChangeReport>.Success(new RuleModeChangeReport(outcome, notes, problem));

    // DECISIONS T4.9-a2 (iii): the current mode writes nothing, but a local demotion that still lowers the rule is said; the
    // database is only read.
    private async Task<IReadOnlyList<string>> DemotionNotesAsync(RuleFile rule, CancellationToken cancellationToken)
    {
        var opened = await openDatabase(cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return ["whether a local demotion still applies could not be checked: " + opened.Error.Message];
        }

        if (opened.Value is not { } stores)
        {
            return [];
        }

        var demotions = await stores.Health.ListDemotionsAsync(cancellationToken).ConfigureAwait(false);
        if (!demotions.IsSuccess)
        {
            return ["whether a local demotion still applies could not be checked: " + demotions.Error.Message];
        }

        return demotions.Value.FirstOrDefault(demotion => demotion.RuleId == rule.Id && demotion.DemotedTo < rule.Mode) is { } applies
            ? [$"a local demotion to {RuleModes.ToText(applies.DemotedTo)} still applies; clear it in tenet review."]
            : [];
    }

    // DECISIONS W4-d T4.9 (3): the developer's mode replaces the local demotion; then the index follows the rule files.
    private async Task UpdateDatabaseAsync(string ruleId, List<string> notes, CancellationToken cancellationToken)
    {
        var opened = await openDatabase(cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            notes.Add("the local demotion was not cleared and the rules index was not rebuilt: " + opened.Error.Message);
            return;
        }

        if (opened.Value is not { } stores)
        {
            return;
        }

        var cleared = await stores.Health.ClearDemotionAsync(ruleId, cancellationToken).ConfigureAwait(false);
        if (!cleared.IsSuccess)
        {
            notes.Add($"the local demotion of {ruleId} was not cleared: {cleared.Error.Message}");
        }
        else if (cleared.Value)
        {
            notes.Add($"the local demotion of {ruleId} was cleared: the mode in its rule file applies again.");
        }

        var reloaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        var replaced = reloaded.IsSuccess
            ? await stores.Index.ReplaceAllAsync([.. reloaded.Value.Rules.Select(rule => NewRuleIndexEntry.From(rule, redactor))], cancellationToken)
                .ConfigureAwait(false)
            : Result.Failure(reloaded.Error);
        if (!replaced.IsSuccess)
        {
            notes.Add("the rules index was not rebuilt: " + replaced.Error.Message);
        }
    }

    private async Task UpdateAgentsBlockAsync(List<string> notes, CancellationToken cancellationToken)
    {
        var block = await agents.UpdateAsync(cancellationToken).ConfigureAwait(false);
        if (!block.IsSuccess)
        {
            notes.Add("AGENTS.md was not updated: " + block.Error.Message);
        }
        else if (block.Value.Outcome == AgentsBlockOutcome.NotInstalled)
        {
            notes.Add("AGENTS.md has no Tenet block, so it does not show this change: run tenet init to add the block.");
        }
    }
}

using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// <c>tenet rule mode</c>'s work (SPEC.md §2, §4.1, §5.5, §7.12; FR-17; DECISIONS W4-d T4.9 (2)-(4)): a developer's explicit
/// change of a rule's mode (R-SEC-7, <see cref="RuleModeLifecycle"/> with <see cref="RuleModeActor.Developer"/>). Only
/// <c>mode</c> changes in the rule file; <c>approved_by</c> and <c>approved_at</c> stay. It runs no rule test and no check
/// engine, since the check itself does not change. The rule file is written first; then the rule's local demotion is
/// cleared, the rules index rebuilt and the AGENTS.md block updated, and a failure of any of these is only a note, so
/// setting <c>off</c> works even when the database does not. Setting the mode a rule already has writes nothing.
/// </summary>
public sealed class RuleModeChange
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

    /// <summary>Sets the mode of the rule <paramref name="ruleId"/> (a slug) to <paramref name="mode"/>; fails only when the rule file cannot be written.</summary>
    public async Task<Result<RuleModeChangeReport>> SetAsync(string ruleId, RuleMode mode, CancellationToken cancellationToken)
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

        var moved = RuleModeLifecycle.Transition(rule.Mode, mode, RuleModeActor.Developer);
        if (!moved.IsSuccess)
        {
            return Report(RuleModeChangeOutcome.AlreadyInMode, []);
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

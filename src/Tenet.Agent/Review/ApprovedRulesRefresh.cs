using Tenet.Core.Checks;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Agent.Review;

/// <summary>
/// The steps after a rule is approved (SPEC.md §7.7 steps 8 and 9; DECISIONS P3-9 (g), (q)): the rules index is rebuilt
/// from the rule files that load, then the AGENTS.md block is updated. Neither undoes the approval: each failure, and an
/// AGENTS.md with no block, is a note.
/// </summary>
public sealed class ApprovedRulesRefresh
{
    private readonly IRuleFileStore ruleFiles;
    private readonly IRuleIndex index;
    private readonly IAgentsBlockWriter agents;
    private readonly IRedactor redactor;

    public ApprovedRulesRefresh(IRuleFileStore ruleFiles, IRuleIndex index, IAgentsBlockWriter agents, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(redactor);
        this.ruleFiles = ruleFiles;
        this.index = index;
        this.agents = agents;
        this.redactor = redactor;
    }

    /// <summary>Rebuilds the index and the block; returns a note for each step that did not complete.</summary>
    public async Task<IReadOnlyList<string>> RefreshAsync(CancellationToken cancellationToken)
    {
        var notes = new List<string>();
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            notes.Add("the rules index was not rebuilt: " + loaded.Error.Message);
        }
        else
        {
            var replaced = await index.ReplaceAllAsync(
                [.. loaded.Value.Rules.Select(rule => NewRuleIndexEntry.From(rule, redactor))], cancellationToken).ConfigureAwait(false);
            if (!replaced.IsSuccess)
            {
                notes.Add("the rules index was not rebuilt: " + replaced.Error.Message);
            }
        }

        var block = await agents.UpdateAsync(cancellationToken).ConfigureAwait(false);
        if (!block.IsSuccess)
        {
            notes.Add("AGENTS.md was not updated: " + block.Error.Message);
        }
        else if (block.Value.Outcome == AgentsBlockOutcome.NotInstalled)
        {
            notes.Add("AGENTS.md has no Tenet block, so it does not list this rule: run tenet init to add the block (SPEC.md §5.5).");
        }

        return notes;
    }
}

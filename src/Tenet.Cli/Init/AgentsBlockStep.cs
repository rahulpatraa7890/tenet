using Tenet.Core.Config;
using Tenet.Core.Handoff;
using Tenet.Core.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Writes the managed block into <c>AGENTS.md</c> (SPEC.md §2, §5.5), listing the approved rules in warn or block mode
/// and creating the file when there is none. Only the text between the markers is ever changed; a file whose block is
/// already current is not written. The writer is made from the repo config, which init loads first, because summaries
/// are redacted with its extra patterns (DECISIONS P3-10 d).
/// </summary>
internal sealed class AgentsBlockStep(Func<RepoConfig, Result<IAgentsBlockWriter>> createWriter) : IInitStep
{
    private const string FileName = "AGENTS.md";

    /// <inheritdoc />
    public async Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken)
    {
        var writer = createWriter(context.Config);
        if (!writer.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, writer.Error.Message)];
        }

        var written = await writer.Value.InstallAsync(cancellationToken).ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, written.Error.Message)];
        }

        var block = written.Value.Outcome switch
        {
            AgentsBlockOutcome.Created => new InitMessage(InitOutcome.Changed, $"Created {FileName} with Tenet's block."),
            AgentsBlockOutcome.Added => new InitMessage(InitOutcome.Changed, $"Added Tenet's block to {FileName}."),
            AgentsBlockOutcome.Updated => new InitMessage(InitOutcome.Changed, $"Updated Tenet's block in {FileName}."),
            AgentsBlockOutcome.Unchanged => new InitMessage(InitOutcome.Unchanged, $"{FileName} already has Tenet's block."),

            // InstallAsync creates or appends the block, so NotInstalled (or a value added later) here is a bug.
            _ => throw new InvalidOperationException($"InstallAsync returned {written.Value.Outcome}."),
        };

        // Only a count: rule file names are repository text, and `tenet doctor` names each file with its problem.
        var notLoaded = written.Value.RuleFilesNotLoaded;
        return notLoaded == 0
            ? [block]
            : [block, new InitMessage(InitOutcome.Note, FormattableString.Invariant($"{notLoaded} rule file(s) did not load; run `tenet doctor`."))];
    }
}

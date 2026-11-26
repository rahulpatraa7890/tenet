using Tenet.Core.Init;
using Tenet.Handoff.AgentsBlock;

namespace Tenet.Cli.Init;

/// <summary>
/// Writes the managed block into <c>AGENTS.md</c> (SPEC.md §2, §5.5), creating the file when there is none. Only the
/// text between the markers is ever changed; a file whose block is already current is not written.
/// </summary>
internal sealed class AgentsBlockStep(GuardedFiles files) : IInitStep
{
    private const string FileName = "AGENTS.md";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InitMessage>>([Write(context.RepositoryRoot)]);

    private InitMessage Write(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, FileName);
        var read = files.ReadText(repositoryRoot, path);
        if (!read.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        // No rule is approved before Phase 3. TODO(T3.10): list the approved warn and block rules.
        var lineBreak = read.Value is { } existing ? TextLines.LineBreakOf(existing) : "\n";
        var merged = AgentsBlockText.Merge(read.Value, AgentsBlockText.Render([], lineBreak), lineBreak);
        if (!merged.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, merged.Error.Message);
        }

        if (merged.Value == read.Value)
        {
            return new InitMessage(InitOutcome.Unchanged, $"{FileName} already has Tenet's block.");
        }

        var written = files.WriteText(repositoryRoot, path, merged.Value, executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, read.Value is null ? $"Created {FileName} with Tenet's block." : $"Added Tenet's block to {FileName}.")
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }
}

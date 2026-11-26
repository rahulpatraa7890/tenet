using Tenet.Cli.Init;
using Tenet.Core.Init;
using Tenet.Handoff.AgentsBlock;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Takes the managed block out of <c>AGENTS.md</c> (SPEC.md §5.5, §7.15); every other line stays. The file itself is never
/// deleted: <c>.tenet/installed.yml</c> does not list it, so an AGENTS.md init created is left empty, and said so.
/// </summary>
internal sealed class AgentsBlockRemovalStep(GuardedFiles files) : IUninstallStep
{
    private const string FileName = "AGENTS.md";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Remove(context.RepositoryRoot));

    private IReadOnlyList<InitMessage> Remove(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, FileName);
        var read = files.ReadText(repositoryRoot, path);
        if (!read.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, read.Error.Message)];
        }

        if (read.Value is not { } text)
        {
            return [];
        }

        var removed = AgentsBlockText.Remove(text, TextLines.LineBreakOf(text));
        if (!removed.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, removed.Error.Message)];
        }

        if (removed.Value == text)
        {
            return [new InitMessage(InitOutcome.Unchanged, $"{FileName} has no Tenet block.")];
        }

        var written = files.WriteText(repositoryRoot, path, removed.Value, executable: false);
        if (!written.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, written.Error.Message)];
        }

        return removed.Value.Length == 0
            ? [new InitMessage(InitOutcome.Changed, $"Removed Tenet's block from {FileName}, which is empty now; delete it if you do not need it.")]
            : [new InitMessage(InitOutcome.Changed, $"Removed Tenet's block from {FileName}.")];
    }
}

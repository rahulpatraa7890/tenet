using Tenet.Core.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Adds the one include line <c>@AGENTS.md</c> to <c>CLAUDE.md</c> (SPEC.md §2; R-SEC-6), so Claude Code reads the
/// project rules. A <c>CLAUDE.md</c> that is a link (often to AGENTS.md itself) is left as it is.
/// </summary>
internal sealed class ClaudeIncludeStep(GuardedFiles files) : IInitStep
{
    private const string FileName = "CLAUDE.md";
    private const string IncludeLine = "@AGENTS.md";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InitMessage>>([Write(context.RepositoryRoot)]);

    private InitMessage Write(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, FileName);
        var read = files.ReadText(repositoryRoot, path);
        if (!read.IsSuccess)
        {
            return read.Error.Code == ErrorCode.PathIsLink
                ? new InitMessage(InitOutcome.Note, $"{FileName} is a link, so Tenet did not add `{IncludeLine}` to it; if it points to AGENTS.md, nothing is needed.")
                : new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        if (read.Value is { } existing && existing.Split('\n').Any(line => line.Trim() == IncludeLine))
        {
            return new InitMessage(InitOutcome.Unchanged, $"{FileName} already includes AGENTS.md.");
        }

        var text = read.Value is { } kept
            ? MarkedLines.Insert(kept, kept.Length, [IncludeLine], TextLines.LineBreakOf(kept))
            : IncludeLine + "\n";
        var written = files.WriteText(repositoryRoot, path, text, executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, read.Value is null ? $"Created {FileName}: {IncludeLine}." : $"Added `{IncludeLine}` to {FileName}.")
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }
}

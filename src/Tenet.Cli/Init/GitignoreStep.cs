using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Adds Tenet's local files to <c>.gitignore</c> (SPEC.md §7.11): the database, the logs and, unless
/// <c>handoff.commit</c> is on, the handoff. A line already there is not added again.
/// </summary>
internal sealed class GitignoreStep(GuardedFiles files) : IInitStep
{
    private const string FileName = ".gitignore";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InitMessage>>([Write(context)]);

    private InitMessage Write(InitContext context)
    {
        string[] entries = [".tenet/tenet.db*", ".tenet/logs/", ".tenet/installed.yml", ".tenet/empty-attributes", .. context.Config.Handoff.Commit ? Array.Empty<string>() : [".tenet/HANDOFF.md"]];
        var path = Path.Combine(context.RepositoryRoot, FileName);
        var read = files.ReadText(context.RepositoryRoot, path);
        if (!read.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        var existing = read.Value ?? "";
        var present = existing.Split('\n').Select(line => line.Trim()).ToHashSet(StringComparer.Ordinal);
        var missing = entries.Where(entry => !present.Contains(entry)).ToList();
        if (missing.Count == 0)
        {
            return new InitMessage(InitOutcome.Unchanged, $"{FileName} already ignores Tenet's local files.");
        }

        var written = files.WriteText(
            context.RepositoryRoot, path, MarkedLines.Insert(existing, existing.Length, missing, TextLines.LineBreakOf(existing)), executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, $"Added {string.Join(", ", missing)} to {FileName}.")
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }
}

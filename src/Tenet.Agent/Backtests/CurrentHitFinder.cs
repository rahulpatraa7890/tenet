using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// Finds a backtest's current hits (SPEC.md §7.6; DECISIONS P3-6 (g)): the rule runs once (R-PERF-3) on the tracked files
/// it applies to, as they are in the working tree. Gitlinks, files missing from the working tree, and files that are
/// links or lie below a linked folder are skipped, so ast-grep never reads outside the repository.
/// </summary>
internal sealed class CurrentHitFinder(IGitIndex index, ICheckEngine engine, string repoRoot)
{
    // Every index entry at or below the repository root.
    private static readonly string[] Everything = ["."];

    /// <summary>The current hits in file, then line order, one per line.</summary>
    public async Task<Result<IReadOnlyList<CurrentHit>>> FindAsync(RuleCheck rule, RuleFileMatcher matcher, CancellationToken cancellationToken)
    {
        var entries = await index.EntriesAsync(Everything, cancellationToken).ConfigureAwait(false);
        if (!entries.IsSuccess)
        {
            return Result<IReadOnlyList<CurrentHit>>.Failure(entries.Error);
        }

        var folders = new Dictionary<string, bool>(StringComparer.Ordinal);
        string[] files =
        [
            .. entries.Value
                .Where(entry => !entry.IsGitlink && matcher.Matches(entry.Path))
                .Select(entry => entry.Path)
                .Distinct(StringComparer.Ordinal)
                .Where(path => IsPlainFile(path, folders)),
        ];
        var hits = await engine.RunAsync([rule], repoRoot, files, cancellationToken).ConfigureAwait(false);
        if (!hits.IsSuccess)
        {
            return Result<IReadOnlyList<CurrentHit>>.Failure(hits.Error);
        }

        return Result<IReadOnlyList<CurrentHit>>.Success(
        [
            .. hits.Value
                .Select(hit => (hit.File, hit.Line))
                .Distinct()
                .OrderBy(hit => hit.File, StringComparer.Ordinal)
                .ThenBy(hit => hit.Line)
                .Select(hit => new CurrentHit(hit.File, hit.Line, null)),
        ]);
    }

    private bool IsPlainFile(string path, Dictionary<string, bool> folders)
    {
        var file = new FileInfo(Path.Combine(repoRoot, path));
        return file.Exists && file.LinkTarget is null && FolderIsPlain(Path.GetDirectoryName(path.Replace('/', Path.DirectorySeparatorChar)), folders);
    }

    // True when no folder from the repository root down to `folder` is a link; answers are kept per folder.
    private bool FolderIsPlain(string? folder, Dictionary<string, bool> folders)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return true;
        }

        if (!folders.TryGetValue(folder, out var plain))
        {
            plain = new DirectoryInfo(Path.Combine(repoRoot, folder)).LinkTarget is null
                && FolderIsPlain(Path.GetDirectoryName(folder), folders);
            folders[folder] = plain;
        }

        return plain;
    }
}

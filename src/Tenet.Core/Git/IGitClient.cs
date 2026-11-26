using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// The only way Tenet runs git (R-SEC-10). Every call carries the flags of SPEC.md §7.13. The hostile-repository
/// tests show that, with them, none of the routes listed there runs a program or fetches: fsmonitor, external diff
/// (also in a submodule), textconv, clean and process filters, the signature program, submodule filters and lazy
/// fetch. The operations used here (log, show, diff, patch-id, config, rev-parse, ls-files, --version) trigger no git hook.
/// </summary>
public interface IGitClient
{
    /// <summary>
    /// The commits reachable from <paramref name="revision"/>, newest first, at most <paramref name="maxCount"/>, each
    /// with its <c>git patch-id --stable</c>; a commit with no diff of its own (empty, or a merge) has none (null).
    /// </summary>
    Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken);

    /// <summary>The text of the file at the repository-relative <paramref name="path"/> in <paramref name="revision"/>.</summary>
    Task<Result<string>> ShowFileAsync(string revision, string path, CancellationToken cancellationToken);

    /// <summary>The changed lines of the working tree against <c>HEAD</c> (staged and unstaged).</summary>
    Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(CancellationToken cancellationToken);

    /// <summary>The changed lines of the index against <c>HEAD</c> (what the next commit would contain).</summary>
    Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(CancellationToken cancellationToken);

    /// <summary>Where git runs this repository's hooks: <c>core.hooksPath</c> when set, else the hooks folder of the git directory.</summary>
    Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The version of the installed git (<c>git --version</c>, SPEC.md §7.14); <see cref="ErrorCode.GitTooOld"/> when
    /// git is too old to take the safe options of §7.13.
    /// </summary>
    Task<Result<Version>> VersionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Which of <paramref name="paths"/> (repository-relative, forward slashes, fixed by Tenet) are in the index
    /// (<c>git ls-files</c>): committed or staged, matched in any case; the result holds the index's own names. Used to
    /// refuse a database the repository ships (SPEC.md §5.7).
    /// </summary>
    Task<Result<IReadOnlyList<string>>> TrackedFilesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken);
}

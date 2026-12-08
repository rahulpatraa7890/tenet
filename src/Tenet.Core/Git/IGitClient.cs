using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// The only way Tenet runs git (R-SEC-10). Every call carries the flags of SPEC.md §7.13. The hostile-repository
/// tests show that, with them, none of the routes listed there runs a program or fetches: fsmonitor, external diff
/// (also in a submodule), textconv, clean and process filters, the signature program, submodule filters and lazy
/// fetch. The operations used here (log, show, diff, patch-id, config, rev-parse, --version) trigger no git hook.
/// Questions about the index are <see cref="IGitIndex"/>.
/// </summary>
public interface IGitClient
{
    /// <summary>
    /// The commits reachable from <paramref name="revision"/>, newest first, at most <paramref name="maxCount"/>, each
    /// with its <c>git patch-id --stable</c>; a commit with no diff of its own (empty, or a merge) has none (null), and so has
    /// one whose patch is over the <c>log -p</c> limit (<see cref="Commit.PatchTooLarge"/>, SPEC.md §7.1).
    /// </summary>
    Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken);

    /// <summary>
    /// The text of the file at the repository-relative <paramref name="path"/> in <paramref name="revision"/>; git's output
    /// may hold at most <paramref name="maxOutputBytes"/>, a limit the caller's task names in SPEC.md §7.13.
    /// </summary>
    Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken);

    /// <summary>The changed lines of the working tree against <c>HEAD</c> (staged and unstaged); the diff may hold at most <paramref name="maxOutputBytes"/>.</summary>
    Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken);

    /// <summary>The changed lines of the index against <c>HEAD</c> (what the next commit would contain); the diff may hold at most <paramref name="maxOutputBytes"/>.</summary>
    Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken);

    /// <summary>Where git runs this repository's hooks: <c>core.hooksPath</c> when set, else the hooks folder of the git directory.</summary>
    Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The version of the installed git (<c>git --version</c>, SPEC.md §7.14); <see cref="ErrorCode.GitTooOld"/> when
    /// git is too old to take the safe options of §7.13.
    /// </summary>
    Task<Result<Version>> VersionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// True when <c>HEAD</c> names a commit; false in a repository with no commit yet, which has nothing to record
    /// (SPEC.md §7.1, owner decision 2026-11-26).
    /// </summary>
    Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken);
}

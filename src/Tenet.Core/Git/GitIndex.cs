using System.Text.RegularExpressions;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// <see cref="IGitIndex"/> over the git CLI (R-PAT-2, Adapter), through the same hardened command line as
/// <see cref="GitClient"/> (<see cref="HardenedGit"/>, SPEC.md §7.13). The runner it is given carries the time limit
/// (R-PERF-4); the repository root comes from Tenet, never from repository content.
/// </summary>
public sealed partial class GitIndex : IGitIndex, IGitIndexListing, IGitUntrackedFiles
{
    // The index mode of a gitlink: a submodule's commit recorded in place of a folder.
    private const string GitlinkMode = "160000 ";

    private readonly HardenedGit git;

    /// <summary>
    /// Asks git's index in <paramref name="repositoryRoot"/> through <paramref name="runner"/>, with git started by the
    /// full path that <paramref name="executables"/> finds in PATH (DECISIONS G4-b).
    /// </summary>
    public GitIndex(IProcessRunner runner, IExecutableLocator executables, string repositoryRoot) =>
        git = new HardenedGit(runner, executables, repositoryRoot);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<GitIndexEntry>>> EntriesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        ListAsync(paths, GitOutputLimits.IndexListing, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<GitIndexEntry>>> ListAsync(IReadOnlyList<string> paths, int maxOutputBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxOutputBytes, 1);
        if (paths.Count == 0)
        {
            return Result<IReadOnlyList<GitIndexEntry>>.Success([]);
        }

        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<GitIndexEntry>>.Failure(safety.Error);
        }

        // ls-files reads the index only. `literal` makes a glob character in a path plain text; `icase` counts a file
        // committed as `.Tenet/TENET.db`, which a case-insensitive file system checks out as the same file.
        var listed = await git.RunAsync(
            GitCommandLine.Plain(
                safety.Value, "ls-files", ["-z", "--stage", "--", .. paths.Select(path => ":(literal,icase)" + path)], maxOutputBytes),
            cancellationToken).ConfigureAwait(false);
        return listed.IsSuccess ? Entries(listed.Value.StandardOutput) : Result<IReadOnlyList<GitIndexEntry>>.Failure(listed.Error);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<string>>> UntrackedAsync(CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<string>>.Failure(safety.Error);
        }

        // --exclude-standard reads .gitignore, .git/info/exclude and core.excludesFile only as patterns, never as a program.
        var listed = await git.RunAsync(
            GitCommandLine.Plain(safety.Value, "ls-files", ["-z", "--others", "--exclude-standard", "--"], GitOutputLimits.IndexListing),
            cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess)
        {
            return Result<IReadOnlyList<string>>.Failure(listed.Error);
        }

        // A listing cut off before its last NUL is refused rather than read; a nested repository is listed as `<folder>/`.
        var output = listed.Value.StandardOutput;
        return output.Length > 0 && !output.EndsWith('\0')
            ? Result<IReadOnlyList<string>>.Failure(new Error(ErrorCode.GitFailed, "git ls-files returned an untracked file list Tenet cannot read."))
            : Result<IReadOnlyList<string>>.Success([.. output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(path => !path.EndsWith('/'))]);
    }

    // Each NUL-ended record is "<mode> <object> <stage>\t<path>"; a gitlink (submodule) has mode 160000. The path is
    // everything after the first tab (with -z it may hold tabs and line breaks). Output in any other shape, or cut off
    // before its last NUL, is refused rather than guessed at: half an answer must not read as "not tracked".
    private static Result<IReadOnlyList<GitIndexEntry>> Entries(string output)
    {
        if (output.Length > 0 && !output.EndsWith('\0'))
        {
            return Unreadable();
        }

        var entries = new List<GitIndexEntry>();
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = record.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0 || tab == record.Length - 1 || !StageInfo().IsMatch(record.AsSpan(0, tab)))
            {
                return Unreadable();
            }

            entries.Add(new GitIndexEntry(record[(tab + 1)..], record.StartsWith(GitlinkMode, StringComparison.Ordinal)));
        }

        return Result<IReadOnlyList<GitIndexEntry>>.Success(entries);
    }

    private static Result<IReadOnlyList<GitIndexEntry>> Unreadable() =>
        Result<IReadOnlyList<GitIndexEntry>>.Failure(new Error(ErrorCode.GitFailed, "git ls-files returned an index entry Tenet cannot read."));

    // "<six octal digits> <SHA-1 or SHA-256 object id> <stage 0 to 3>", nothing before or after (\z, not $: $ would
    // also match before a final line break).
    [GeneratedRegex(@"\A[0-7]{6} (?:[0-9a-f]{40}|[0-9a-f]{64}) [0-3]\z", RegexOptions.CultureInvariant)]
    private static partial Regex StageInfo();
}

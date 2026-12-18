using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// <see cref="IGitClient"/> over the git CLI (R-PAT-2, Adapter). Every command runs through <see cref="HardenedGit"/>:
/// each operation first lists the repository's filter drivers and object format with a hardened <c>git config</c>, then
/// runs its commands with every flag of SPEC.md §7.13. The runner it is given carries the time limit (R-PERF-4); the
/// repository root comes from Tenet, never from repository content. Questions about the index are <see cref="GitIndex"/>.
/// </summary>
public sealed class GitClient : IGitClient, IGitHistory, IGitChanges
{
    // %x00 before each record: an empty field marks where the next commit starts, since a file name is never empty.
    private const string LogFormat = "--format=%x00%H%x00%cI%x00%an%x00%B";

    // The backtest's listing: each commit's sha and parents, then its file names (DECISIONS P3-6 (c)).
    private const string HistoryFormat = "--format=%x00%H%x00%P";

    // A path given to git is never read as a pattern (pathspec magic).
    private const string LiteralPathspec = ":(literal)";

    // git config exits with 1 when no key matches.
    private const int ConfigNoMatchExitCode = 1;

    // git rev-parse --verify --quiet exits 1 when the revision names nothing.
    private const int VerifyNoMatchExitCode = 1;

    private readonly HardenedGit git;

    /// <summary>
    /// Runs git in <paramref name="repositoryRoot"/> through <paramref name="runner"/>, started by the full path that
    /// <paramref name="executables"/> finds in PATH (DECISIONS G4-b). Every call sets
    /// <c>core.attributesFile=/dev/null</c>, so the user's global attributes name no filter (SPEC.md §7.13).
    /// </summary>
    public GitClient(IProcessRunner runner, IExecutableLocator executables, string repositoryRoot) =>
        git = new HardenedGit(runner, executables, repositoryRoot);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        return LogRangeAsync([$"--max-count={maxCount}", "--end-of-options", revision, "--"], cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        var utc = since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        return LogRangeAsync([$"--since={utc}", "--end-of-options", revision, "--"], cancellationToken);
    }

    // The commits of `range` with their patch ids: one metadata log, then one log -p and one patch-id call.
    private async Task<Result<IReadOnlyList<Commit>>> LogRangeAsync(string[] range, CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(safety.Error);
        }

        var metadata = await git.RunAsync(
            GitCommandLine.History(safety.Value, "log", ["-z", "--name-only", LogFormat, .. range], GitOutputLimits.LogMetadata),
            cancellationToken).ConfigureAwait(false);
        if (!metadata.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(metadata.Error);
        }

        var ids = await PatchIdsAsync(safety.Value, range, cancellationToken).ConfigureAwait(false);
        if (ids.IsSuccess)
        {
            return GitLogParser.Parse(metadata.Value.StandardOutput, ids.Value);
        }

        if (ids.Error.Code != ErrorCode.ProcessOutputTooLarge)
        {
            return Result<IReadOnlyList<Commit>>.Failure(ids.Error);
        }

        // SPEC.md §7.1 (owner decision 2026-12-08): the patches of the batch are over the log -p limit, so each commit
        // is asked for on its own; one still over it gets no patch id and is de-duplicated by its sha only.
        var listed = GitLogParser.Parse(metadata.Value.StandardOutput, new Dictionary<string, string>());
        return listed.IsSuccess
            ? await OneByOneAsync(safety.Value, listed.Value, cancellationToken).ConfigureAwait(false)
            : listed;
    }

    // The patch id of each commit in `range` that has a diff of its own, from one log -p and one patch-id call.
    private async Task<Result<IReadOnlyDictionary<string, string>>> PatchIdsAsync(
        GitSafety safety, string[] range, CancellationToken cancellationToken)
    {
        // git patch-id reads "commit <sha>" headers followed by each commit's patch; the medium format has them.
        // Three lines of context, whatever diff.context says, and git's raw bytes: patch ids must be git's own.
        var patches = await git.RunAsync(
            GitCommandLine.History(safety, "log", ["-p", "-U3", "--format=medium", "--no-decorate", .. range], GitOutputLimits.Patches),
            cancellationToken).ConfigureAwait(false);
        if (!patches.IsSuccess)
        {
            return Result<IReadOnlyDictionary<string, string>>.Failure(patches.Error);
        }

        var patchIds = await git.RunAsync(
            GitCommandLine.Plain(safety, "patch-id", ["--stable"], GitOutputLimits.PatchIds, patches.Value.StandardOutputBytes),
            cancellationToken).ConfigureAwait(false);
        return patchIds.IsSuccess
            ? PatchIdParser.Parse(patchIds.Value.StandardOutput)
            : Result<IReadOnlyDictionary<string, string>>.Failure(patchIds.Error);
    }

    private async Task<Result<IReadOnlyList<Commit>>> OneByOneAsync(
        GitSafety safety, IReadOnlyList<Commit> listed, CancellationToken cancellationToken)
    {
        var commits = new List<Commit>(listed.Count);
        foreach (var commit in listed)
        {
            var ids = await PatchIdsAsync(safety, ["--max-count=1", "--end-of-options", commit.Sha, "--"], cancellationToken)
                .ConfigureAwait(false);
            if (ids.IsSuccess)
            {
                commits.Add(commit with { PatchId = ids.Value.GetValueOrDefault(commit.Sha) });
            }
            else if (ids.Error.Code == ErrorCode.ProcessOutputTooLarge)
            {
                commits.Add(commit with { PatchTooLarge = true });
            }
            else
            {
                return Result<IReadOnlyList<Commit>>.Failure(ids.Error);
            }
        }

        return Result<IReadOnlyList<Commit>>.Success(commits);
    }

    /// <inheritdoc />
    public async Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<string>.Failure(safety.Error);
        }

        var show = await git.RunAsync(
            GitCommandLine.History(safety.Value, "show", ["--end-of-options", $"{revision}:{path}", "--"], maxOutputBytes),
            cancellationToken).ConfigureAwait(false);
        return show.IsSuccess ? Result<string>.Success(show.Value.StandardOutput) : Result<string>.Failure(show.Error);
    }

    /// <inheritdoc />
    public async Task<Result<HistoryPage>> FirstParentHistoryAsync(
        int skip, int maxCount, int maxOutputBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<HistoryPage>.Failure(safety.Error);
        }

        // --diff-merges and --root are explicit, so log.showRoot or a diff setting in the repository's config cannot change
        // which files a merge or a root commit lists.
        var log = await git.RunAsync(
            GitCommandLine.History(
                safety.Value,
                "log",
                [
                    "-z", "--name-only", "--first-parent", "--diff-merges=first-parent", "--root", HistoryFormat,
                    $"--skip={skip}", $"--max-count={maxCount}", "--end-of-options", "HEAD", "--",
                ],
                maxOutputBytes),
            cancellationToken).ConfigureAwait(false);
        if (!log.IsSuccess)
        {
            return Result<HistoryPage>.Failure(log.Error);
        }

        var commits = GitHistoryParser.Parse(log.Value.StandardOutput);
        return commits.IsSuccess
            ? Result<HistoryPage>.Success(new HistoryPage(commits.Value, log.Value.StandardOutputBytes.Length))
            : Result<HistoryPage>.Failure(commits.Error);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<FileLineChanges>>> CommitChangesAsync(
        string commit, string? firstParent, IReadOnlyList<string> paths, int maxOutputBytes, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(commit);
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return Result<IReadOnlyList<FileLineChanges>>.Success([]);
        }

        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<FileLineChanges>>.Failure(safety.Error);
        }

        var changes = new List<FileLineChanges>();
        var used = 0;
        foreach (var batch in PathBatches(paths))
        {
            // `literal`: a path from git's own listing is never read as a pattern.
            var diff = await git.RunAsync(
                GitCommandLine.Diff(
                    safety.Value,
                    ["--unified=0", "--end-of-options", firstParent ?? safety.Value.EmptyTree, commit, "--", .. batch.Select(path => LiteralPathspec + path)],
                    maxOutputBytes - used),
                cancellationToken).ConfigureAwait(false);
            if (!diff.IsSuccess)
            {
                return Result<IReadOnlyList<FileLineChanges>>.Failure(diff.Error);
            }

            used += diff.Value.StandardOutputBytes.Length;
            changes.AddRange(UnifiedDiffParser.ParseLineChanges(diff.Value.StandardOutput));
        }

        return Result<IReadOnlyList<FileLineChanges>>.Success(changes);
    }

    // Windows limits a command line to 32,767 characters: the paths go in batches of at most this many characters each,
    // counted as Windows quotes them; the rest of the command line stays far below the remainder.
    private static IEnumerable<IReadOnlyList<string>> PathBatches(IReadOnlyList<string> paths)
    {
        const int Budget = 16_000;
        var batch = new List<string>();
        var length = 0;
        foreach (var path in paths)
        {
            var cost = path.Length + LiteralPathspec.Length + 3 + path.Count(character => character is '"' or '\\');
            if (batch.Count > 0 && length + cost > Budget)
            {
                yield return batch;
                (batch, length) = ([], 0);
            }

            batch.Add(path);
            length += cost;
        }

        yield return batch;
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
        DiffHunksAsync(["HEAD", "--"], maxOutputBytes, cancellationToken);

    // Without HEAD, --cached compares the index with HEAD, or with nothing before the first commit.
    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
        DiffHunksAsync(["--cached", "--"], maxOutputBytes, cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> UnstagedDiffAsync(CancellationToken cancellationToken) =>
        DiffHunksAsync(["--"], GitOutputLimits.Diff, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<DiffHunk>>> CommitDiffAsync(string? parent, string commit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(commit);
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<DiffHunk>>.Failure(safety.Error);
        }

        var diff = await git.RunAsync(
            GitCommandLine.Diff(safety.Value, ["--unified=0", "--end-of-options", parent ?? safety.Value.EmptyTree, commit, "--"], GitOutputLimits.Diff),
            cancellationToken).ConfigureAwait(false);
        return diff.IsSuccess
            ? Result<IReadOnlyList<DiffHunk>>.Success(UnifiedDiffParser.Parse(diff.Value.StandardOutput))
            : Result<IReadOnlyList<DiffHunk>>.Failure(diff.Error);
    }

    /// <inheritdoc />
    public Task<Result<bool>> CommitExistsAsync(string revision, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        return VerifyCommitAsync(revision, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<bool>> IsShallowAsync(CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<bool>.Failure(safety.Error);
        }

        var run = await git.RunAsync(
            GitCommandLine.Plain(safety.Value, "rev-parse", ["--is-shallow-repository"], GitOutputLimits.Small), cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<bool>.Failure(run.Error);
        }

        return SingleLine(run.Value.StandardOutput) switch
        {
            "true" => Result<bool>.Success(true),
            "false" => Result<bool>.Success(false),
            _ => Result<bool>.Failure(new Error(ErrorCode.GitFailed, "git rev-parse --is-shallow-repository did not answer true or false.")),
        };
    }

    /// <inheritdoc />
    public async Task<Result<string>> ShowStagedFileAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<string>.Failure(safety.Error);
        }

        // `:0:<path>` is the stage-0 entry of exactly that path; a bare `:<path>` would read a path such as `1:a` as stage 1.
        var show = await git.RunAsync(
            GitCommandLine.History(safety.Value, "show", ["--end-of-options", $":0:{path}", "--"], GitOutputLimits.StagedFile),
            cancellationToken).ConfigureAwait(false);
        return show.IsSuccess ? Result<string>.Success(show.Value.StandardOutput) : Result<string>.Failure(show.Error);
    }

    /// <inheritdoc />
    public async Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<GitHooksLocation>.Failure(safety.Error);
        }

        // Exit 1: the key is not set, so git uses the hooks folder of the git directory.
        var configQuery = GitCommandLine.Plain(safety.Value, "config", ["--get", "core.hooksPath"], GitOutputLimits.Small);
        var configured = await git.RunAnyExitAsync(configQuery, cancellationToken).ConfigureAwait(false);
        if (!configured.IsSuccess)
        {
            return Result<GitHooksLocation>.Failure(configured.Error);
        }

        if (configured.Value.ExitCode is not (0 or ConfigNoMatchExitCode))
        {
            return Result<GitHooksLocation>.Failure(HardenedGit.Failed(configQuery, configured.Value));
        }

        // --git-path resolves core.hooksPath (also one set outside the repository) and linked worktrees the way git does;
        // --git-common-dir is the git directory whose own hooks folder git uses when core.hooksPath is not set.
        var directory = await git.RunAsync(
            GitCommandLine.Plain(safety.Value, "rev-parse", ["--git-path", "hooks", "--git-common-dir"], GitOutputLimits.Small), cancellationToken).ConfigureAwait(false);
        if (!directory.IsSuccess)
        {
            return Result<GitHooksLocation>.Failure(directory.Error);
        }

        var configuredPath = configured.Value.ExitCode == 0 ? SingleLine(configured.Value.StandardOutput) : null;
        var lines = directory.Value.StandardOutput.Split('\n', 3);
        var hooksDirectory = lines.Length == 3 && lines[2].Length == 0 ? SingleLine(lines[0]) : null;
        var commonDirectory = lines.Length == 3 && lines[2].Length == 0 ? SingleLine(lines[1]) : null;
        if (string.IsNullOrEmpty(hooksDirectory) || string.IsNullOrEmpty(commonDirectory) || (configured.Value.ExitCode == 0 && configuredPath is null))
        {
            return Result<GitHooksLocation>.Failure(new Error(ErrorCode.GitFailed, "git returned no usable hooks folder."));
        }

        return Result<GitHooksLocation>.Success(new GitHooksLocation(
            configuredPath?.Length > 0 ? configuredPath : null,
            Path.GetFullPath(Path.Combine(git.RepositoryRoot, hooksDirectory)),
            Path.GetFullPath(Path.Combine(git.RepositoryRoot, commonDirectory, "hooks"))));
    }

    /// <inheritdoc />
    public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => VerifyCommitAsync("HEAD", cancellationToken);

    // True when `revision` names a commit. --quiet: a revision that names none exits 1 with no message; any other exit code
    // is a failure.
    private async Task<Result<bool>> VerifyCommitAsync(string revision, CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<bool>.Failure(safety.Error);
        }

        var query = GitCommandLine.Plain(safety.Value, "rev-parse", ["--verify", "--quiet", "--end-of-options", revision + "^{commit}"], GitOutputLimits.Small);
        var run = await git.RunAnyExitAsync(query, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<bool>.Failure(run.Error);
        }

        return run.Value.ExitCode switch
        {
            0 => Result<bool>.Success(true),
            VerifyNoMatchExitCode => Result<bool>.Success(false),
            _ => Result<bool>.Failure(HardenedGit.Failed(query, run.Value)),
        };
    }

    /// <inheritdoc />
    public async Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<string?>.Failure(safety.Error);
        }

        // Exit 1: the key is not set anywhere git looks; that is no name, not a failure.
        var query = GitCommandLine.Plain(safety.Value, "config", ["--get", "user.name"], GitOutputLimits.Small);
        var run = await git.RunAnyExitAsync(query, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<string?>.Failure(run.Error);
        }

        return run.Value.ExitCode switch
        {
            0 => Result<string?>.Success(WithoutFinalLineBreak(run.Value.StandardOutput)),
            ConfigNoMatchExitCode => Result<string?>.Success(null),
            _ => Result<string?>.Failure(HardenedGit.Failed(query, run.Value)),
        };
    }

    // The value as git gives it, without the one line break git ends it with; the caller checks the rest (SPEC.md §5.3).
    private static string WithoutFinalLineBreak(string output) =>
        output.EndsWith("\r\n", StringComparison.Ordinal) ? output[..^2]
        : output.EndsWith('\n') ? output[..^1]
        : output;

    /// <inheritdoc />
    public async Task<Result<Version>> VersionAsync(CancellationToken cancellationToken)
    {
        var query = GitCommandLine.VersionQuery(git.RepositoryRoot);
        var run = await git.RunAnyExitAsync(query, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<Version>.Failure(run.Error);
        }

        // git before 2.45 rejects the option with its usage exit code (129); any other failure is reported as it is.
        if (run.Value.ExitCode != 0)
        {
            return Result<Version>.Failure(run.Value.StandardError.Contains("--no-lazy-fetch", StringComparison.Ordinal)
                ? new Error(ErrorCode.GitTooOld, $"git does not know --no-lazy-fetch, so it is older than {GitVersion.Minimum}.")
                : HardenedGit.Failed(query, run.Value));
        }

        return GitVersion.Parse(run.Value.StandardOutput) is { } version
            ? Result<Version>.Success(version)
            : Result<Version>.Failure(new Error(ErrorCode.GitFailed, "git --version did not print a version."));
    }

    // One line of output with its line break removed; null when there are more lines or a NUL, which no path has.
    private static string? SingleLine(string output)
    {
        var line = output.EndsWith('\n') ? output[..^1] : output;
        line = line.EndsWith('\r') ? line[..^1] : line;
        return line.AsSpan().IndexOfAny('\n', '\0') >= 0 || line.Contains('\r', StringComparison.Ordinal) ? null : line;
    }

    private async Task<Result<IReadOnlyList<DiffHunk>>> DiffHunksAsync(string[] what, int maxOutputBytes, CancellationToken cancellationToken)
    {
        var safety = await git.SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<DiffHunk>>.Failure(safety.Error);
        }

        var diff = await git.RunAsync(
            GitCommandLine.Diff(safety.Value, ["--unified=0", .. what], maxOutputBytes), cancellationToken).ConfigureAwait(false);
        return diff.IsSuccess
            ? Result<IReadOnlyList<DiffHunk>>.Success(UnifiedDiffParser.Parse(diff.Value.StandardOutput))
            : Result<IReadOnlyList<DiffHunk>>.Failure(diff.Error);
    }
}

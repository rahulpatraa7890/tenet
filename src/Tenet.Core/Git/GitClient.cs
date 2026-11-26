using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// <see cref="IGitClient"/> and <see cref="IGitIndex"/> over the git CLI (R-PAT-2, Adapter). Each operation first lists
/// the repository's filter drivers and object format with a hardened <c>git config</c>, then runs its commands with
/// every flag of SPEC.md §7.13. The runner it is given carries the time limit (R-PERF-4); the repository root comes from Tenet, never from
/// repository content.
/// </summary>
public sealed class GitClient : IGitClient, IGitIndex
{
    // %x00 before each record: an empty field marks where the next commit starts, since a file name is never empty.
    private const string LogFormat = "--format=%x00%H%x00%cI%x00%an%x00%B";
    private const int MaxErrorLength = 300;

    // git config exits with 1 when no key matches: the repository simply names no filter driver.
    private const int ConfigNoMatchExitCode = 1;

    // git rev-parse --verify --quiet exits 1 when the revision names nothing.
    private const int VerifyNoMatchExitCode = 1;

    // The index mode of a gitlink: a submodule's commit recorded in place of a folder.
    private const string GitlinkMode = "160000 ";

    private readonly IProcessRunner runner;
    private readonly string repositoryRoot;

    /// <summary>
    /// Runs git in <paramref name="repositoryRoot"/> through <paramref name="runner"/>. Every call sets
    /// <c>core.attributesFile=/dev/null</c>, so the user's global attributes name no filter (SPEC.md §7.13).
    /// </summary>
    public GitClient(IProcessRunner runner, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.runner = runner;
        this.repositoryRoot = Path.GetFullPath(repositoryRoot);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        var safety = await SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(safety.Error);
        }

        string[] range = [$"--max-count={maxCount}", "--end-of-options", revision, "--"];
        var metadata = await RunAsync(
            GitCommandLine.History(safety.Value, "log", ["-z", "--name-only", LogFormat, .. range]),
            cancellationToken).ConfigureAwait(false);
        if (!metadata.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(metadata.Error);
        }

        // git patch-id reads "commit <sha>" headers followed by each commit's patch; the medium format has them.
        // Three lines of context, whatever diff.context says, and git's raw bytes: patch ids must be git's own.
        var patches = await RunAsync(
            GitCommandLine.History(safety.Value, "log", ["-p", "-U3", "--format=medium", "--no-decorate", .. range]),
            cancellationToken).ConfigureAwait(false);
        if (!patches.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(patches.Error);
        }

        var patchIds = await RunAsync(
            GitCommandLine.Plain(safety.Value, "patch-id", ["--stable"], patches.Value.StandardOutputBytes),
            cancellationToken).ConfigureAwait(false);
        if (!patchIds.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(patchIds.Error);
        }

        var ids = PatchIdParser.Parse(patchIds.Value.StandardOutput);
        return ids.IsSuccess
            ? GitLogParser.Parse(metadata.Value.StandardOutput, ids.Value)
            : Result<IReadOnlyList<Commit>>.Failure(ids.Error);
    }

    /// <inheritdoc />
    public async Task<Result<string>> ShowFileAsync(string revision, string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var safety = await SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<string>.Failure(safety.Error);
        }

        var show = await RunAsync(
            GitCommandLine.History(safety.Value, "show", ["--end-of-options", $"{revision}:{path}", "--"]),
            cancellationToken).ConfigureAwait(false);
        return show.IsSuccess ? Result<string>.Success(show.Value.StandardOutput) : Result<string>.Failure(show.Error);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(CancellationToken cancellationToken) =>
        DiffHunksAsync(["HEAD", "--"], cancellationToken);

    // Without HEAD, --cached compares the index with HEAD, or with nothing before the first commit.
    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(CancellationToken cancellationToken) =>
        DiffHunksAsync(["--cached", "--"], cancellationToken);

    /// <inheritdoc />
    public async Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken)
    {
        var safety = await SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<GitHooksLocation>.Failure(safety.Error);
        }

        // Exit 1: the key is not set, so git uses the hooks folder of the git directory.
        var configQuery = GitCommandLine.Plain(safety.Value, "config", ["--get", "core.hooksPath"]);
        var configured = await runner.RunAsync(configQuery.Request, cancellationToken).ConfigureAwait(false);
        if (!configured.IsSuccess)
        {
            return Result<GitHooksLocation>.Failure(configured.Error);
        }

        if (configured.Value.ExitCode is not (0 or ConfigNoMatchExitCode))
        {
            return Result<GitHooksLocation>.Failure(Failed(configQuery, configured.Value));
        }

        // --git-path resolves core.hooksPath (also one set outside the repository) and linked worktrees the way git does.
        var directory = await RunAsync(
            GitCommandLine.Plain(safety.Value, "rev-parse", ["--git-path", "hooks"]), cancellationToken).ConfigureAwait(false);
        if (!directory.IsSuccess)
        {
            return Result<GitHooksLocation>.Failure(directory.Error);
        }

        var configuredPath = configured.Value.ExitCode == 0 ? SingleLine(configured.Value.StandardOutput) : null;
        var hooksDirectory = SingleLine(directory.Value.StandardOutput);
        if (string.IsNullOrEmpty(hooksDirectory) || (configured.Value.ExitCode == 0 && configuredPath is null))
        {
            return Result<GitHooksLocation>.Failure(new Error(ErrorCode.GitFailed, "git returned no usable hooks folder."));
        }

        return Result<GitHooksLocation>.Success(new GitHooksLocation(
            configuredPath?.Length > 0 ? configuredPath : null,
            Path.GetFullPath(Path.Combine(repositoryRoot, hooksDirectory))));
    }

    /// <inheritdoc />
    public async Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken)
    {
        var safety = await SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<bool>.Failure(safety.Error);
        }

        // --quiet: a HEAD that names no commit exits 1 with no message; any other exit code is a failure.
        var query = GitCommandLine.Plain(safety.Value, "rev-parse", ["--verify", "--quiet", "--end-of-options", "HEAD^{commit}"]);
        var run = await runner.RunAsync(query.Request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<bool>.Failure(run.Error);
        }

        return run.Value.ExitCode switch
        {
            0 => Result<bool>.Success(true),
            VerifyNoMatchExitCode => Result<bool>.Success(false),
            _ => Result<bool>.Failure(Failed(query, run.Value)),
        };
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<GitIndexEntry>>> EntriesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return Result<IReadOnlyList<GitIndexEntry>>.Success([]);
        }

        var safety = await SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<GitIndexEntry>>.Failure(safety.Error);
        }

        // ls-files reads the index only. `literal` makes a glob character in a path plain text; `icase` counts a file
        // committed as `.Tenet/TENET.db`, which a case-insensitive file system checks out as the same file.
        var listed = await RunAsync(
            GitCommandLine.Plain(safety.Value, "ls-files", ["-z", "--stage", "--", .. paths.Select(path => ":(literal,icase)" + path)]),
            cancellationToken).ConfigureAwait(false);
        return listed.IsSuccess ? IndexEntries(listed.Value.StandardOutput) : Result<IReadOnlyList<GitIndexEntry>>.Failure(listed.Error);
    }

    // Each NUL-ended record is "<mode> <object> <stage>\t<path>"; a gitlink (submodule) has mode 160000. Output in any
    // other shape is refused rather than guessed at.
    private static Result<IReadOnlyList<GitIndexEntry>> IndexEntries(string output)
    {
        var entries = new List<GitIndexEntry>();
        foreach (var record in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = record.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0 || tab == record.Length - 1)
            {
                return Result<IReadOnlyList<GitIndexEntry>>.Failure(
                    new Error(ErrorCode.GitFailed, "git ls-files returned an index entry Tenet cannot read."));
            }

            entries.Add(new GitIndexEntry(record[(tab + 1)..], record.StartsWith(GitlinkMode, StringComparison.Ordinal)));
        }

        return Result<IReadOnlyList<GitIndexEntry>>.Success(entries);
    }

    // One line of output with its line break removed; null when there are more lines or a NUL, which no path has.
    private static string? SingleLine(string output)
    {
        var line = output.EndsWith('\n') ? output[..^1] : output;
        line = line.EndsWith('\r') ? line[..^1] : line;
        return line.AsSpan().IndexOfAny('\n', '\0') >= 0 || line.Contains('\r', StringComparison.Ordinal) ? null : line;
    }

    private async Task<Result<IReadOnlyList<DiffHunk>>> DiffHunksAsync(string[] what, CancellationToken cancellationToken)
    {
        var safety = await SafetyAsync(cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess)
        {
            return Result<IReadOnlyList<DiffHunk>>.Failure(safety.Error);
        }

        var diff = await RunAsync(
            GitCommandLine.Diff(safety.Value, ["--unified=0", .. what]), cancellationToken).ConfigureAwait(false);
        return diff.IsSuccess
            ? Result<IReadOnlyList<DiffHunk>>.Success(UnifiedDiffParser.Parse(diff.Value.StandardOutput))
            : Result<IReadOnlyList<DiffHunk>>.Failure(diff.Error);
    }

    // Listed again for every operation, so a filter driver added since the last call is still blanked.
    private async Task<Result<GitSafety>> SafetyAsync(CancellationToken cancellationToken)
    {
        var query = GitCommandLine.SafetyQuery(repositoryRoot);
        var run = await runner.RunAsync(query.Request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<GitSafety>.Failure(run.Error);
        }

        return run.Value.ExitCode is 0 or ConfigNoMatchExitCode
            ? GitSafetyParser.Parse(run.Value.ExitCode == 0 ? run.Value.StandardOutputBytes : [], repositoryRoot)
            : Result<GitSafety>.Failure(Failed(query, run.Value));
    }

    private async Task<Result<ProcessOutput>> RunAsync(GitInvocation invocation, CancellationToken cancellationToken)
    {
        var run = await runner.RunAsync(invocation.Request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return run;
        }

        return run.Value.ExitCode == 0 ? run : Result<ProcessOutput>.Failure(Failed(invocation, run.Value));
    }

    private static Error Failed(GitInvocation invocation, ProcessOutput output) =>
        new(ErrorCode.GitFailed,
            $"git {invocation.Subcommand} failed with exit code {output.ExitCode}: {FirstLine(output.StandardError)}");

    private static string FirstLine(string text)
    {
        var line = text.AsSpan().TrimStart();
        var end = line.IndexOfAny('\r', '\n');
        line = end < 0 ? line : line[..end];
        return line.Length <= MaxErrorLength ? line.ToString() : line[..MaxErrorLength].ToString();
    }
}

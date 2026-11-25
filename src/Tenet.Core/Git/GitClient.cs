using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// <see cref="IGitClient"/> over the git CLI (R-PAT-2, Adapter). The runner it is given carries the time limit
/// (R-PERF-4); the repository root comes from Tenet, never from repository content.
/// </summary>
public sealed class GitClient : IGitClient
{
    // %x00 before each record: an empty field marks where the next commit starts, since a file name is never empty.
    private const string LogFormat = "--format=%x00%H%x00%cI%x00%an%x00%B";
    private const int MaxErrorLength = 300;

    // Fixed prefixes and no colour, so a user's diff.noprefix, diff.mnemonicPrefix or color.ui cannot change the
    // output that Tenet parses or the patch ids it computes.
    private static readonly string[] PatchFormat = ["--no-color", "--src-prefix=a/", "--dst-prefix=b/"];

    private readonly IProcessRunner runner;
    private readonly string repositoryRoot;

    /// <summary>Runs git in <paramref name="repositoryRoot"/> through <paramref name="runner"/>.</summary>
    public GitClient(IProcessRunner runner, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.runner = runner;
        this.repositoryRoot = repositoryRoot;
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        string[] range = [$"--max-count={maxCount}", "--end-of-options", revision, "--"];

        var metadata = await RunAsync(
            GitCommandLine.DiffProducing(repositoryRoot, "log", ["-z", "--name-only", "--no-color", LogFormat, .. range]),
            cancellationToken).ConfigureAwait(false);
        if (!metadata.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(metadata.Error);
        }

        // git patch-id reads "commit <sha>" headers followed by each commit's patch; the medium format has them.
        var patches = await RunAsync(
            GitCommandLine.DiffProducing(repositoryRoot, "log", ["-p", "--format=medium", "--no-decorate", .. PatchFormat, .. range]),
            cancellationToken).ConfigureAwait(false);
        if (!patches.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(patches.Error);
        }

        var patchIds = await RunAsync(
            GitCommandLine.Plain(repositoryRoot, "patch-id", ["--stable"], patches.Value),
            cancellationToken).ConfigureAwait(false);
        if (!patchIds.IsSuccess)
        {
            return Result<IReadOnlyList<Commit>>.Failure(patchIds.Error);
        }

        var ids = PatchIdParser.Parse(patchIds.Value);
        return ids.IsSuccess
            ? GitLogParser.Parse(metadata.Value, ids.Value)
            : Result<IReadOnlyList<Commit>>.Failure(ids.Error);
    }

    /// <inheritdoc />
    public Task<Result<string>> ShowFileAsync(string revision, string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        ArgumentException.ThrowIfNullOrEmpty(path);
        return RunAsync(
            GitCommandLine.DiffProducing(repositoryRoot, "show", ["--no-color", "--end-of-options", $"{revision}:{path}", "--"]),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(CancellationToken cancellationToken) =>
        DiffHunksAsync(["HEAD", "--"], cancellationToken);

    // Without HEAD, --cached compares the index with HEAD, or with nothing before the first commit.
    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(CancellationToken cancellationToken) =>
        DiffHunksAsync(["--cached", "--"], cancellationToken);

    private async Task<Result<IReadOnlyList<DiffHunk>>> DiffHunksAsync(string[] what, CancellationToken cancellationToken)
    {
        var diff = await RunAsync(
            GitCommandLine.DiffProducing(repositoryRoot, "diff", ["--unified=0", .. PatchFormat, .. what]),
            cancellationToken).ConfigureAwait(false);
        return diff.IsSuccess
            ? Result<IReadOnlyList<DiffHunk>>.Success(UnifiedDiffParser.Parse(diff.Value))
            : Result<IReadOnlyList<DiffHunk>>.Failure(diff.Error);
    }

    private async Task<Result<string>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        var run = await runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<string>.Failure(run.Error);
        }

        if (run.Value.ExitCode != 0)
        {
            var subcommand = GitCommandLine.SubcommandOf(request);
            return Result<string>.Failure(new Error(
                ErrorCode.GitFailed,
                $"git {subcommand} failed with exit code {run.Value.ExitCode}: {FirstLine(run.Value.StandardError)}"));
        }

        return Result<string>.Success(run.Value.StandardOutput);
    }

    private static string FirstLine(string text)
    {
        var line = text.AsSpan().TrimStart();
        var end = line.IndexOfAny('\r', '\n');
        line = end < 0 ? line : line[..end];
        return line.Length <= MaxErrorLength ? line.ToString() : line[..MaxErrorLength].ToString();
    }
}

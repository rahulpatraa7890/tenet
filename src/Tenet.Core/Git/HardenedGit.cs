using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// Runs git for <see cref="GitClient"/> and <see cref="GitIndex"/> the one hardened way (R-SEC-10, SPEC.md §7.13): before
/// each operation it lists the repository's filter drivers and object format with a hardened <c>git config</c>, so the
/// commands built from that answer blank every filter. The runner it is given carries the time limit (R-PERF-4); the
/// repository root comes from Tenet, never from repository content.
/// </summary>
internal sealed class HardenedGit
{
    private const int MaxErrorLength = 300;

    // git config exits with 1 when no key matches: the repository simply names no filter driver.
    private const int ConfigNoMatchExitCode = 1;

    private readonly IProcessRunner runner;

    public HardenedGit(IProcessRunner runner, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.runner = runner;
        RepositoryRoot = Path.GetFullPath(repositoryRoot);
    }

    /// <summary>The full path of the repository git runs in.</summary>
    public string RepositoryRoot { get; }

    /// <summary>The filter drivers and object format, listed again for every operation, so a driver added since the last call is still blanked.</summary>
    public async Task<Result<GitSafety>> SafetyAsync(CancellationToken cancellationToken)
    {
        var query = GitCommandLine.SafetyQuery(RepositoryRoot);
        var run = await runner.RunAsync(query.Request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<GitSafety>.Failure(run.Error);
        }

        return run.Value.ExitCode is 0 or ConfigNoMatchExitCode
            ? GitSafetyParser.Parse(run.Value.ExitCode == 0 ? run.Value.StandardOutputBytes : [], RepositoryRoot)
            : Result<GitSafety>.Failure(Failed(query, run.Value));
    }

    /// <summary>Runs <paramref name="invocation"/>; any exit code other than 0 is a GitFailed error.</summary>
    public async Task<Result<ProcessOutput>> RunAsync(GitInvocation invocation, CancellationToken cancellationToken)
    {
        var run = await RunAnyExitAsync(invocation, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return run;
        }

        return run.Value.ExitCode == 0 ? run : Result<ProcessOutput>.Failure(Failed(invocation, run.Value));
    }

    /// <summary>Runs <paramref name="invocation"/> and returns its output whatever its exit code; the caller reads the code.</summary>
    public Task<Result<ProcessOutput>> RunAnyExitAsync(GitInvocation invocation, CancellationToken cancellationToken) =>
        runner.RunAsync(invocation.Request, cancellationToken);

    /// <summary>The GitFailed error for <paramref name="invocation"/>, with its exit code and the first line git wrote to standard error.</summary>
    public static Error Failed(GitInvocation invocation, ProcessOutput output) =>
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

using Tenet.Checks.AstGrep;
using Tenet.Checks.Runs;
using Tenet.Checks.Targets;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.Check;

/// <summary>
/// Runs <c>tenet check</c> (SPEC.md §2, §4, §7.8; FR-10; DECISIONS W4-d T4.5 (6), (7)) in the repository of the working
/// folder and prints the report in the chosen format. Exit codes, the highest that applies: 3 when the check could not run
/// (a git, engine or database failure, a refused database under <c>--ci</c>, a shallow CI checkout); 2 for a usage or config
/// error (two modes, <c>--ci</c> with <c>--staged</c>, a bad <c>--files</c> path, no <c>.tenet/</c>, an invalid repo config, a rule file or the rules
/// folder that does not load, the other rules still being checked); 1 for a block-mode violation or a failing rule test; else 0. After a
/// plain check, rule health demotions and a health failure note go to stderr and never change the exit code.
/// </summary>
internal sealed class CheckHandler
{
    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, Result> loadConfig;
    private readonly Func<string, bool, CancellationToken, Task<Result<CheckGraph>>> open;
    private readonly IReadOnlyDictionary<CheckFormat, ICheckReportWriter> writers;
    private readonly AstGrepPaths astGrep;

    /// <summary>
    /// A handler for the working folder <paramref name="workingDirectory"/>. <paramref name="loadConfig"/> checks a
    /// repository's config (its failure is a config error); <paramref name="open"/> builds the check of a repository, under
    /// <c>--ci</c> or not (its failure is exit 3); <paramref name="writers"/> print the report in each format.
    /// </summary>
    public CheckHandler(
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        Func<string, Result> loadConfig,
        Func<string, bool, CancellationToken, Task<Result<CheckGraph>>> open,
        IReadOnlyDictionary<CheckFormat, ICheckReportWriter> writers,
        AstGrepPaths astGrep)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(loadConfig);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(writers);
        ArgumentNullException.ThrowIfNull(astGrep);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.loadConfig = loadConfig;
        this.open = open;
        this.writers = writers;
        this.astGrep = astGrep;
    }

    /// <summary>Runs the check <paramref name="options"/> ask for and returns the exit code.</summary>
    public async Task<int> RunAsync(CheckOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (new[] { options.Changed, options.Staged, options.All }.Count(set => set) > 1)
        {
            return await FailAsync("use only one of --changed, --staged and --all.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        // CI checks the last commit, never the index: a staged file skipped for its size must not pass CI (DECISIONS T4.5-a10).
        if (options.Ci && options.Staged)
        {
            return await FailAsync("--ci checks the last commit; it cannot be used with --staged.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        var cwd = workingDirectory();
        if (TenetFolder.FindRepositoryRoot(cwd) is not { } repositoryRoot)
        {
            return await FailAsync("no .tenet folder in this repository; run tenet init first.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        IReadOnlyList<string>? files = null;
        if (options.Files is { } paths)
        {
            var normalized = FileArguments.Normalize(cwd, repositoryRoot, paths);
            if (!normalized.IsSuccess)
            {
                return await FailAsync(normalized.Error.Message, VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
            }

            files = normalized.Value;
        }

        var config = loadConfig(repositoryRoot);
        if (!config.IsSuccess)
        {
            return await FailAsync(config.Error.Message, VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        var opened = await open(repositoryRoot, options.Ci, cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await InternalFailureAsync(opened.Error).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var mode = options.Staged ? CheckMode.Staged : options.All ? CheckMode.All : CheckMode.Changed;
        var checkedReport = await graph.Service.RunAsync(new CheckRequest(mode, options.Ci, files), cancellationToken).ConfigureAwait(false);
        if (!checkedReport.IsSuccess)
        {
            return await InternalFailureAsync(checkedReport.Error).ConfigureAwait(false);
        }

        var report = checkedReport.Value;
        await writers[options.Format].WriteAsync(report, output, error).ConfigureAwait(false);
        await AnnounceHealthAsync(report).ConfigureAwait(false);
        return report.RuleFileFailures.Count > 0 ? VerbExitCode.UsageOrConfigError
            : report.HasBlockViolation || report.RuleTestFailed ? VerbExitCode.NotDone
            : VerbExitCode.Success;
    }

    // Rule health after a plain check (SPEC.md §7.8, §7.12): each demotion is announced, and a failure is only a note; neither
    // changes the exit code. Both go to stderr in every format, so stdout stays the report (DECISIONS T4.5-a6).
    private async Task AnnounceHealthAsync(CheckReport report)
    {
        if (report.HealthFailure is { } failure)
        {
            await error.WriteLineAsync("tenet check: note: rule health was not evaluated: " + TerminalText.Escape(failure.Message.ReplaceLineEndings(" "))).ConfigureAwait(false);
        }

        foreach (var notice in report.Demotions)
        {
            await error.WriteLineAsync(TerminalText.Escape(notice.Text)).ConfigureAwait(false);
        }
    }

    // A missing ast-grep beside tenet is named, so the fix is clear (DECISIONS P3-3 d).
    private Task<int> InternalFailureAsync(Error failure) =>
        FailAsync(
            (failure.Code is ErrorCode.CheckEngineFailed or ErrorCode.ProcessStartFailed ? BundledAstGrep.Explain(failure, astGrep) : failure.Message).ReplaceLineEndings(" "),
            VerbExitCode.InternalFailure);

    private async Task<int> FailAsync(string message, int exitCode)
    {
        await error.WriteLineAsync("tenet: " + TerminalText.Escape(message)).ConfigureAwait(false);
        return exitCode;
    }
}

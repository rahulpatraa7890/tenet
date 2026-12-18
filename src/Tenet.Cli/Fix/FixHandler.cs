using Tenet.Checks.AstGrep;
using Tenet.Checks.Fixes;
using Tenet.Checks.Targets;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.Fix;

/// <summary>
/// Runs <c>tenet fix</c> (SPEC.md §2, §4, §7.19; FR-24; DECISIONS W4-f T4.15-3 … T4.15-5) in the repository of the working
/// folder, on the developer's command only, and prints what it did. A <c>--files</c> path outside the repository, or with
/// a link on it, is skipped with a warning. Exit codes, the highest that applies: 3 when the fix could not run (a git,
/// engine or database failure); 2 for a usage or config error (no <c>.tenet/</c>, an invalid repo config, an unknown
/// <c>--rule</c> id, a rule file or the rules folder that does not load, the other rules still being used); 1 when a file
/// could not be fixed (the other files are still written); else 0, also when there is nothing to fix.
/// </summary>
internal sealed class FixHandler
{
    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, Result> loadConfig;
    private readonly Func<string, CancellationToken, Task<Result<FixGraph>>> open;
    private readonly AstGrepPaths astGrep;

    /// <summary>
    /// A handler for the working folder <paramref name="workingDirectory"/>. <paramref name="loadConfig"/> checks a
    /// repository's config (its failure is a config error); <paramref name="open"/> builds the fix of a repository (its
    /// failure is exit 3).
    /// </summary>
    public FixHandler(
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        Func<string, Result> loadConfig,
        Func<string, CancellationToken, Task<Result<FixGraph>>> open,
        AstGrepPaths astGrep)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(loadConfig);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(astGrep);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.loadConfig = loadConfig;
        this.open = open;
        this.astGrep = astGrep;
    }

    /// <summary>Runs the fix <paramref name="options"/> ask for and returns the exit code.</summary>
    public async Task<int> RunAsync(FixOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var cwd = workingDirectory();
        if (TenetFolder.FindRepositoryRoot(cwd) is not { } repositoryRoot)
        {
            return await FailAsync("no .tenet folder in this repository; run tenet init first.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        var config = loadConfig(repositoryRoot);
        if (!config.IsSuccess)
        {
            return await FailAsync(config.Error.Message, VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        // Each named path on its own: one outside the repository, or with a link on it, is skipped with a warning.
        List<string>? files = null;
        if (options.Files is { } paths)
        {
            files = [];
            foreach (var path in paths)
            {
                var normalized = FileArguments.Normalize(cwd, repositoryRoot, [path]);
                if (normalized.IsSuccess)
                {
                    files.AddRange(normalized.Value.Where(file => !files.Contains(file, StringComparer.Ordinal)));
                }
                else
                {
                    await error.WriteLineAsync("tenet: fix: skipped " + TerminalText.Escape(normalized.Error.Message)).ConfigureAwait(false);
                }
            }
        }

        var opened = await open(repositoryRoot, cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await InternalFailureAsync(opened.Error).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var fixedReport = await graph.Service.RunAsync(new FixRequest(files, options.Rule, options.DryRun), cancellationToken).ConfigureAwait(false);
        if (!fixedReport.IsSuccess)
        {
            return await InternalFailureAsync(fixedReport.Error).ConfigureAwait(false);
        }

        var report = fixedReport.Value;
        if (report.UnknownRule)
        {
            foreach (var failure in report.RuleFileFailures)
            {
                await error.WriteLineAsync("tenet: rule file not loaded: " + TerminalText.Escape(failure.Error.Message.ReplaceLineEndings(" "))).ConfigureAwait(false);
            }

            return await FailAsync(
                $"unknown rule id {options.Rule}: there is no loaded rule file .tenet/rules/{options.Rule}.yml.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        await FixReportWriter.WriteAsync(report, options.DryRun, output, error).ConfigureAwait(false);
        return report.RuleFileFailures.Count > 0 ? VerbExitCode.UsageOrConfigError
            : report.Failed.Count > 0 ? VerbExitCode.NotDone
            : VerbExitCode.Success;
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

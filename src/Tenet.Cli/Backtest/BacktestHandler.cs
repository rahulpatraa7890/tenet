using Tenet.Agent.Backtests;
using Tenet.Core.Results;
using Tenet.Core.Repository;
using Tenet.Core.Text;

namespace Tenet.Cli.Backtest;

/// <summary>
/// Runs <c>tenet backtest &lt;rule-id&gt;</c> on the repository of the working directory and maps the outcome to the exit
/// codes of SPEC.md §7.6 (DECISIONS P3-6 (l); R-PAT-5): 0 done; 1 a git or check engine failure or a timeout; 2 a
/// candidate id, no Tenet repository here, an invalid config, an unknown rule id or a rule file that does not load.
/// It makes no LLM call and writes nothing (P3-6 (h), (k)).
/// </summary>
internal sealed class BacktestHandler
{
    private static readonly HashSet<ErrorCode> SetupErrors = [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, Result<BacktestGraph>> open;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the
    /// backtest's objects for a repository root, or fails with its config error.
    /// </summary>
    public BacktestHandler(TextWriter output, TextWriter error, Func<string> workingDirectory, Func<string, Result<BacktestGraph>> open)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
    }

    public async Task<int> RunAsync(string id, CancellationToken cancellationToken)
    {
        if (id.Length > 0 && id.All(char.IsAsciiDigit))
        {
            await error.WriteLineAsync("tenet: backtest: candidate ids are not supported yet.").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet backtest inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var graph = open(repoRoot);
        if (!graph.IsSuccess)
        {
            return await FailAsync(graph.Error).ConfigureAwait(false);
        }

        using var opened = graph.Value;
        var evidence = await opened.Service.RunAsync(id, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return await FailAsync(evidence.Error).ConfigureAwait(false);
        }

        foreach (var line in BacktestText.Lines(id, evidence.Value))
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }

        return VerbExitCode.Success;
    }

    private async Task<int> FailAsync(Error failure)
    {
        await error.WriteLineAsync($"tenet: backtest failed: {TerminalText.Escape(failure.Message)}").ConfigureAwait(false);
        return SetupErrors.Contains(failure.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
    }
}

/// <summary>The backtest's service and the log it writes to; disposing it closes the log.</summary>
internal sealed class BacktestGraph(RuleBacktestService service, IDisposable log) : IDisposable
{
    public RuleBacktestService Service { get; } = service;

    public void Dispose() => log.Dispose();
}

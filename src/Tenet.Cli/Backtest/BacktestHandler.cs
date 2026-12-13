using System.Globalization;
using Tenet.Agent.Backtests;
using Tenet.Core.Backtests;
using Tenet.Core.Results;
using Tenet.Core.Repository;
using Tenet.Core.Text;

namespace Tenet.Cli.Backtest;

/// <summary>
/// Runs <c>tenet backtest &lt;candidate-id | rule-id&gt;</c> on the repository of the working directory and maps the outcome
/// to the exit codes of SPEC.md §7.6 (DECISIONS P3-6 (l), P3-6b (d), (f); R-PAT-5): 0 done; 1 a git or check engine
/// failure, a timeout or a busy database; 2 no Tenet repository here, an invalid config, a database newer than Tenet or
/// refused (tracked or linked), an unknown id, a rule file or stored candidate check that does not load, or a candidate
/// that is not proposed. It makes no LLM call; a rule's backtest writes
/// nothing (P3-6 (h), (k)), a candidate's is stored in its <c>backtest_json</c> (P3-6b).
/// </summary>
internal sealed class BacktestHandler
{
    private static readonly HashSet<ErrorCode> SetupErrors = [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.TransitionNotAllowed, ErrorCode.DatabaseNewerThanTenet, ErrorCode.PathIsLink];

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
        var isCandidate = id.Length > 0 && id.All(char.IsAsciiDigit);
        var evidence = isCandidate
            ? await RunCandidateAsync(opened, id, cancellationToken).ConfigureAwait(false)
            : await opened.Service.RunAsync(id, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return await FailAsync(evidence.Error).ConfigureAwait(false);
        }

        foreach (var line in BacktestText.Lines(id, evidence.Value))
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }

        if (isCandidate)
        {
            await output.WriteLineAsync(BacktestText.Stored(id)).ConfigureAwait(false);
        }

        return VerbExitCode.Success;
    }

    // DECISIONS P3-6b: an argument made only of digits is a candidate id; one too large for an id names no candidate.
    private static async Task<Result<BacktestEvidence>> RunCandidateAsync(BacktestGraph opened, string id, CancellationToken cancellationToken)
    {
        if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var candidateId))
        {
            return Result<BacktestEvidence>.Failure(CandidateBacktestService.Unknown);
        }

        var service = await opened.Candidates(cancellationToken).ConfigureAwait(false);
        return service.IsSuccess
            ? await service.Value.RunAsync(candidateId, cancellationToken).ConfigureAwait(false)
            : Result<BacktestEvidence>.Failure(service.Error);
    }

    private async Task<int> FailAsync(Error failure)
    {
        await error.WriteLineAsync($"tenet: backtest failed: {TerminalText.Escape(failure.Message)}").ConfigureAwait(false);
        return SetupErrors.Contains(failure.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
    }
}

/// <summary>
/// The backtest's services and the log they write to; disposing it closes the log. The candidate service opens the
/// database only when asked, so a rule's backtest touches no database.
/// </summary>
internal sealed class BacktestGraph(
    RuleBacktestService service, Func<CancellationToken, Task<Result<CandidateBacktestService>>> candidates, IDisposable log) : IDisposable
{
    public RuleBacktestService Service { get; } = service;

    /// <summary>Opens the database and returns the candidate backtest over it, or the database error.</summary>
    public Func<CancellationToken, Task<Result<CandidateBacktestService>>> Candidates { get; } = candidates;

    public void Dispose() => log.Dispose();
}

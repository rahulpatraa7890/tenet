using System.Globalization;
using Tenet.Core.Capture;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Sync;

/// <summary>
/// Runs <c>tenet sync</c> on the repository of the working directory and maps the outcome to the exit codes of SPEC.md
/// §4 and §7.1 (R-PAT-5): 0 synced; 1 it could not be done (the database stayed locked, git failed); 2 no Tenet
/// repository here, a config error, or a refused database (tracked, linked, or in a submodule or nested repository).
/// </summary>
internal sealed class SyncHandler
{
    // R-PERF-4: every git process has a time limit; a CLI verb is not bound by the hook budget.
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private static readonly HashSet<ErrorCode> ConfigErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly IClaudeHome claudeHome;

    public SyncHandler(TextWriter output, TextWriter error, Func<string> workingDirectory, IClaudeHome claudeHome)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(claudeHome);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.claudeHome = claudeHome;
    }

    public async Task<int> RunAsync(bool history, CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet sync inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var opened = await RepositoryGraph.OpenAsync(
                repoRoot, SqliteConnectionFactory.DefaultBusyTimeout, new TimeoutProcessRunner(new SystemProcessRunner(), GitTimeout), CompositionRoot.Executables(), checkTracked: true, cancellationToken)
            .ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await FailAsync(opened.Error).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var synced = await graph.Sync(claudeHome).RunAsync(repoRoot, history, cancellationToken).ConfigureAwait(false);
        if (!synced.IsSuccess)
        {
            return await FailAsync(synced.Error).ConfigureAwait(false);
        }

        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"tenet: synced: {synced.Value.SessionsRead} session(s) with new transcript lines, {synced.Value.CommitsRecorded} new commit(s) recorded.")).ConfigureAwait(false);
        if (synced.Value.History is { } imported)
        {
            await output.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"tenet: history: {imported.SessionsImported} transcript(s) imported, {imported.CommitsRecorded} commit(s) of the last {graph.Config.Learning.HistoryDays} day(s) recorded.")).ConfigureAwait(false);
        }

        return VerbExitCode.Success;
    }

    private async Task<int> FailAsync(Error failure)
    {
        await error.WriteLineAsync($"tenet: sync failed: {failure.Message.ReplaceLineEndings(" ")}").ConfigureAwait(false);
        return ConfigErrors.Contains(failure.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
    }
}

using System.Globalization;
using Tenet.Core.Capture;
using Tenet.Core.Processes;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Sync;

/// <summary>
/// One sync of a Tenet repository (SPEC.md §7.1; with <c>history</c>, §7.18): opens its object graph, runs the sync and
/// returns sync's messages, or why it could not be done. Shared by <c>tenet sync</c> and the history import that
/// <c>tenet init</c> offers, which print the failure each in its own words. No network is used (R-SEC-14).
/// </summary>
internal sealed class SyncRunner
{
    // R-PERF-4: every git process has a time limit; a CLI verb is not bound by the hook budget.
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private readonly IClaudeHome claudeHome;

    public SyncRunner(IClaudeHome claudeHome)
    {
        ArgumentNullException.ThrowIfNull(claudeHome);
        this.claudeHome = claudeHome;
    }

    /// <summary>Syncs the repository at <paramref name="repoRoot"/>; with <paramref name="history"/> also imports its history.</summary>
    public async Task<Result<IReadOnlyList<string>>> RunAsync(string repoRoot, bool history, CancellationToken cancellationToken)
    {
        var opened = await RepositoryGraph.OpenAsync(
                repoRoot, SqliteConnectionFactory.DefaultBusyTimeout, new TimeoutProcessRunner(new SystemProcessRunner(), GitTimeout), CompositionRoot.Executables(), checkTracked: true, cancellationToken)
            .ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return Result<IReadOnlyList<string>>.Failure(opened.Error);
        }

        using var graph = opened.Value;
        var synced = await graph.Sync(claudeHome).RunAsync(repoRoot, history, cancellationToken).ConfigureAwait(false);
        if (!synced.IsSuccess)
        {
            return Result<IReadOnlyList<string>>.Failure(synced.Error);
        }

        List<string> messages =
        [
            string.Create(
                CultureInfo.InvariantCulture,
                $"tenet: synced: {synced.Value.SessionsRead} session(s) with new transcript lines, {synced.Value.CommitsRecorded} new commit(s) recorded."),
        ];
        if (synced.Value.History is { } imported)
        {
            messages.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"tenet: history: {imported.SessionsImported} transcript(s) imported, {imported.CommitsRecorded} commit(s) of the last {graph.Config.Learning.HistoryDays} day(s) recorded."));
        }

        return Result<IReadOnlyList<string>>.Success(messages);
    }
}

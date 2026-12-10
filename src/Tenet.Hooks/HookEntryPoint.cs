using Tenet.Core.Hooks;
using Tenet.Core.Storage;

namespace Tenet.Hooks;

/// <summary>
/// The top level of one <c>tenet hook</c> call: reads the payload through the tool's adapter, runs the work, and writes
/// the response, all inside Tenet's own time budget (SPEC.md §3.3, R-PERF-1). Any failure or overrun ends in the
/// adapter's fail-open output (SPEC.md §4.2): Tenet must never break the user's AI tool or block a commit by failing.
/// </summary>
public sealed class HookEntryPoint
{
    // R-PERF-1: a hook finishes in under 2 s; checks.timeout_ms (at most 2,000) may only lower it (SPEC.md §5.2).
    private static readonly TimeSpan MaximumBudget = TimeSpan.FromSeconds(2);

    private readonly IHookAdapter adapter;
    private readonly HookWork work;
    private readonly TimeSpan budget;

    /// <summary>Runs <paramref name="work"/> for calls read by <paramref name="adapter"/>, within <paramref name="budget"/> (above zero, at most 2 s).</summary>
    public HookEntryPoint(IHookAdapter adapter, HookWork work, TimeSpan budget)
        : this(adapter, work, budget, MaximumBudget)
    {
    }

    /// <summary>
    /// For tests of what a hook does, not how fast (Tenet.Cli's test overload): <paramref name="budget"/> may be up to
    /// <paramref name="maximumBudget"/>, so a loaded test machine cannot turn the outcome into a budget stop.
    /// </summary>
    internal HookEntryPoint(IHookAdapter adapter, HookWork work, TimeSpan budget, TimeSpan maximumBudget)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budget, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(budget, maximumBudget);
        this.adapter = adapter;
        this.work = work;
        this.budget = budget;
    }

    /// <summary>
    /// Handles the call of <paramref name="hookEvent"/> whose payload is <paramref name="payload"/> (stdin), run in
    /// <paramref name="workingDirectory"/>. Never throws: every outcome is output for the calling tool.
    /// </summary>
    public async Task<HookOutput> RunAsync(
        string hookEvent,
        Stream payload,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        // The budget has its own source, so the warning can tell a real overrun from a stop asked for by the caller.
        using var overrun = new CancellationTokenSource();
        overrun.CancelAfter(budget);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, overrun.Token);

        // On a thread-pool thread, so work that blocks its thread or ignores its token (a stdin read that cannot be
        // cancelled, a stuck lock) still cannot hold the hook past the budget: the call returns, and the process exits.
        var run = Task.Run(() => RunWithinBudgetAsync(hookEvent, payload, workingDirectory, limit.Token), CancellationToken.None);
        var stop = Task.Delay(Timeout.Infinite, limit.Token);

        if (await Task.WhenAny(run, stop).ConfigureAwait(false) != run)
        {
            return adapter.FailOpen(Stopped(overrun.IsCancellationRequested));
        }

        try
        {
            return await run.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            return adapter.FailOpen(Stopped(overrun.IsCancellationRequested));
        }
        catch (SqliteLibraryUnavailableException exception)
        {
            // An installation problem, not a bug: its fixed message names the missing library (SPEC.md §4.2).
            return adapter.FailOpen($"tenet: hook stopped: {exception.Message}; nothing more was done.");
        }
        catch (Exception exception)
        {
            // R-CODE-6: the hook entry point is one of the two places allowed to catch everything; it applies §4.2.
            // Only the kind of failure is shown: an exception message can quote payload or transcript text (R-ERR-5).
            return adapter.FailOpen($"tenet: hook stopped: internal error ({exception.GetType().Name}); nothing more was done.");
        }
    }

    private async Task<HookOutput> RunWithinBudgetAsync(
        string hookEvent,
        Stream payload,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var request = await adapter.ReadRequestAsync(hookEvent, payload, workingDirectory, cancellationToken).ConfigureAwait(false);
        if (!request.IsSuccess)
        {
            return adapter.FailOpen($"tenet: hook skipped: {request.Error.Message}");
        }

        var response = await work(request.Value, cancellationToken).ConfigureAwait(false);
        return response.IsSuccess
            ? adapter.WriteResponse(request.Value, response.Value)
            : adapter.FailOpen($"tenet: hook stopped: {response.Error.Message}");
    }

    private string Stopped(bool budgetRanOut) => budgetRanOut
        ? $"tenet: hook stopped: it did not finish within {budget.TotalMilliseconds:0} ms; nothing more was done."
        : "tenet: hook stopped: it was cancelled; nothing more was done.";
}

using Tenet.Capture.Sync;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Capture;

/// <summary>
/// The session-start hook (SPEC.md §3.1): registers the session and its model, then runs a sync of the repository, timed
/// by the hook's budget.
/// </summary>
public sealed class SessionStartCapture
{
    private readonly string repoRoot;
    private readonly AgentSessionCapture session;
    private readonly RepositorySync sync;

    /// <summary>Creates the session-start work for the repository at <paramref name="repoRoot"/>.</summary>
    public SessionStartCapture(string repoRoot, AgentSessionCapture session, RepositorySync sync)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(sync);
        this.repoRoot = repoRoot;
        this.session = session;
        this.sync = sync;
    }

    /// <summary>The <see cref="HookWork"/> of session-start.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        var captured = await session.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (!captured.IsSuccess)
        {
            return captured;
        }

        var synced = await sync.RunAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        return synced.IsSuccess ? captured : Result<HookResponse>.Failure(synced.Error);
    }
}

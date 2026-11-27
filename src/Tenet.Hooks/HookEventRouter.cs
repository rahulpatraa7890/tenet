using System.Collections.Frozen;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks;

/// <summary>
/// Picks the work registered for a hook call's event (SPEC.md §3.1; R-PAT-3): the composition root registers one
/// <see cref="HookWork"/> per event, and an event with none does nothing, so adding an event's work adds a registration,
/// not a branch.
/// </summary>
public sealed class HookEventRouter
{
    private readonly FrozenDictionary<HookEvent, HookWork> work;

    /// <summary>Routes each event to its entry in <paramref name="work"/>.</summary>
    public HookEventRouter(IReadOnlyDictionary<HookEvent, HookWork> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        this.work = work.ToFrozenDictionary();
    }

    /// <summary>Runs the work of <paramref name="request"/>'s event; <see cref="HookResponse.Nothing"/> when it has none.</summary>
    public Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return work.TryGetValue(request.Event, out var eventWork)
            ? eventWork(request, cancellationToken)
            : Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));
    }
}

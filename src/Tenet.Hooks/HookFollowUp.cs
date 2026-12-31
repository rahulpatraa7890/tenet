using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks;

/// <summary>
/// One step of a hook call after its check (SPEC.md §3.3): its <paramref name="Name"/> for the log, the work time that must
/// remain before the stop point for it to start (<paramref name="MinimumTimeLeft"/>), and its work, which must stop when
/// its token fires. <see cref="HookStepRunner"/> runs it.
/// </summary>
public sealed record HookFollowUp(string Name, TimeSpan MinimumTimeLeft, Func<HookRequest, CancellationToken, Task<Result>> Run)
{
    /// <summary>
    /// True for a step that does not start when the hook's result is a block (exit 2), because its work may not observe
    /// cancellation and could overrun the stop point, which would turn the block into a fail-open exit (owner decision
    /// 2026-12-18, DECISIONS T4.6-i): rule health, and the handoff of T5.4; and capture in <c>post-tool-use</c> (owner
    /// decision 2026-12-24, T4.6-j).
    /// </summary>
    public bool SkippedOnBlock { get; init; }
}

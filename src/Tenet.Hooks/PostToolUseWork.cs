using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks;

/// <summary>
/// The work of a post-tool-use call (SPEC.md §3.1, §3.3; DECISIONS W4-f T4.6-2, T4.10-1, T4.6-i, T4.6-j): the check first, then
/// each later step in order (capture, then the handoff from T5.4, then rule health), each run by the hook's
/// <see cref="HookStepRunner"/> (minimum work time, stop point, no start of a step marked so when the check's result is a
/// block). A later step's failure, skip or overrun is only logged; the check's result is the call's result, so exit 2 with
/// the violation message wins over any later failure.
/// </summary>
public sealed class PostToolUseWork
{
    private readonly HookWork check;
    private readonly IReadOnlyList<HookFollowUp> followUps;
    private readonly HookStepRunner steps;

    /// <summary>Runs <paramref name="check"/>, then <paramref name="followUps"/> in order through <paramref name="steps"/>.</summary>
    public PostToolUseWork(HookWork check, IReadOnlyList<HookFollowUp> followUps, HookStepRunner steps)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(followUps);
        ArgumentNullException.ThrowIfNull(steps);
        this.check = check;
        this.followUps = followUps;
        this.steps = steps;
    }

    /// <summary>The <see cref="HookWork"/> of post-tool-use.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        var checkResult = await check(request, cancellationToken).ConfigureAwait(false);
        var blocking = checkResult.IsSuccess && checkResult.Value.HasBlockModeViolation;
        foreach (var step in followUps)
        {
            await steps.RunAsync(step, request, blocking, cancellationToken).ConfigureAwait(false);
        }

        return checkResult;
    }
}

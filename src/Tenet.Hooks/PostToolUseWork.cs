using Microsoft.Extensions.Logging;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks;

/// <summary>
/// One step of a post-tool-use call after the check (SPEC.md §3.3): its <paramref name="Name"/> for the log, the work time
/// that must remain before the stop point for it to start (<paramref name="MinimumTimeLeft"/>), and its work, which must stop
/// when its token fires.
/// </summary>
public sealed record HookFollowUp(string Name, TimeSpan MinimumTimeLeft, Func<HookRequest, CancellationToken, Task<Result>> Run);

/// <summary>
/// The work of a post-tool-use call (SPEC.md §3.1, §3.3; DECISIONS W4-f T4.6-2, T4.10-1): the check first, then each
/// later step in order (capture, then the handoff from T5.4, then rule health from T4.10, which come with their tasks),
/// each only when its minimum work time remains before the stop point. A later step's failure, skip or overrun is only
/// logged; the check's result is the call's result, so exit 2 with the violation message wins over any later failure.
/// </summary>
public sealed partial class PostToolUseWork
{
    // A later step is stopped this long before the stop point, so the check's result is written before the budget ends.
    private static readonly TimeSpan StepMargin = TimeSpan.FromMilliseconds(50);

    private readonly HookWork check;
    private readonly IReadOnlyList<HookFollowUp> followUps;
    private readonly Func<TimeSpan> timeLeft;
    private readonly ILogger logger;

    /// <summary>
    /// Runs <paramref name="check"/>, then <paramref name="followUps"/> in order; <paramref name="timeLeft"/> gives the work
    /// time left before the stop point (SPEC.md §3.3: about 200 ms before the budget ends).
    /// </summary>
    public PostToolUseWork(HookWork check, IReadOnlyList<HookFollowUp> followUps, Func<TimeSpan> timeLeft, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(followUps);
        ArgumentNullException.ThrowIfNull(timeLeft);
        ArgumentNullException.ThrowIfNull(logger);
        this.check = check;
        this.followUps = followUps;
        this.timeLeft = timeLeft;
        this.logger = logger;
    }

    /// <summary>The <see cref="HookWork"/> of post-tool-use.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        var checkResult = await check(request, cancellationToken).ConfigureAwait(false);
        foreach (var step in followUps)
        {
            await RunStepAsync(step, request, cancellationToken).ConfigureAwait(false);
        }

        return checkResult;
    }

    private async Task RunStepAsync(HookFollowUp step, HookRequest request, CancellationToken cancellationToken)
    {
        var left = timeLeft();
        if (left < step.MinimumTimeLeft)
        {
            StepSkipped(logger, step.Name, (long)left.TotalMilliseconds);
            return;
        }

        using var stepLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stepLimit.CancelAfter(left - StepMargin);
        try
        {
            var outcome = await step.Run(request, stepLimit.Token).ConfigureAwait(false);
            if (!outcome.IsSuccess)
            {
                StepFailed(logger, step.Name, outcome.Error.Message);
            }
        }
        catch (OperationCanceledException) when (stepLimit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            StepStopped(logger, step.Name);
        }
    }

    [LoggerMessage(EventId = 145, Level = LogLevel.Warning,
        Message = "post-tool-use: {Step} was skipped: only {LeftMs} ms of work time were left")]
    private static partial void StepSkipped(ILogger logger, string step, long leftMs);

    [LoggerMessage(EventId = 146, Level = LogLevel.Warning, Message = "post-tool-use: {Step} failed: {Reason}")]
    private static partial void StepFailed(ILogger logger, string step, string reason);

    [LoggerMessage(EventId = 147, Level = LogLevel.Warning, Message = "post-tool-use: {Step} was stopped at the end of the work time")]
    private static partial void StepStopped(ILogger logger, string step);
}

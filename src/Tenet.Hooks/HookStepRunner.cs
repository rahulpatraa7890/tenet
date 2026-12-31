using Microsoft.Extensions.Logging;
using Tenet.Core.Hooks;

namespace Tenet.Hooks;

/// <summary>
/// The one place that runs a step after a hook's check (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.6-2, T4.10-1, T4.6-h,
/// T4.6-i, T4.6-j), in <c>post-tool-use</c> and <c>pre-commit</c>: a step marked <see cref="HookFollowUp.SkippedOnBlock"/> does not
/// start when the hook's result is a block; a step starts only when at least its minimum work time remains before the stop
/// point, and is stopped this runner's margin before that point. A skip, a failure or an overrun is logged once, here, and
/// never changes the hook's result.
/// </summary>
public sealed partial class HookStepRunner
{
    // A step is stopped this long before the stop point, so the hook's result is written before the budget ends.
    private static readonly TimeSpan StepMargin = TimeSpan.FromMilliseconds(50);

    private readonly Func<TimeSpan> timeLeft;
    private readonly ILogger logger;

    /// <summary>
    /// <paramref name="timeLeft"/> gives the work time left before the stop point (SPEC.md §3.3: about 200 ms before the
    /// budget ends).
    /// </summary>
    public HookStepRunner(Func<TimeSpan> timeLeft, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(timeLeft);
        ArgumentNullException.ThrowIfNull(logger);
        this.timeLeft = timeLeft;
        this.logger = logger;
    }

    /// <summary>
    /// Runs <paramref name="step"/> for <paramref name="request"/>; <paramref name="blocking"/> is true when the hook's
    /// result is a block (exit 2).
    /// </summary>
    public async Task RunAsync(HookFollowUp step, HookRequest request, bool blocking, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (blocking && step.SkippedOnBlock)
        {
            SkippedForBlock(logger, step.Name);
            return;
        }

        var left = timeLeft();
        if (left < step.MinimumTimeLeft)
        {
            Skipped(logger, step.Name, (long)left.TotalMilliseconds);
            return;
        }

        using var stepLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stepLimit.CancelAfter(left - StepMargin);
        try
        {
            var outcome = await step.Run(request, stepLimit.Token).ConfigureAwait(false);
            if (!outcome.IsSuccess)
            {
                Failed(logger, step.Name, outcome.Error.Message);
            }
        }
        catch (OperationCanceledException) when (stepLimit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            Stopped(logger, step.Name);
        }
    }

    [LoggerMessage(EventId = 145, Level = LogLevel.Warning, Message = "{Step} was skipped: only {LeftMs} ms of work time were left")]
    private static partial void Skipped(ILogger logger, string step, long leftMs);

    [LoggerMessage(EventId = 146, Level = LogLevel.Warning, Message = "{Step} failed: {Reason}")]
    private static partial void Failed(ILogger logger, string step, string reason);

    [LoggerMessage(EventId = 147, Level = LogLevel.Warning, Message = "{Step} was stopped at the end of the work time")]
    private static partial void Stopped(ILogger logger, string step);

    [LoggerMessage(EventId = 151, Level = LogLevel.Information,
        Message = "{Step} was skipped: the hook's result is a block, which a step that may overrun must not lose; it runs at a later hook call or check")]
    private static partial void SkippedForBlock(ILogger logger, string step);
}

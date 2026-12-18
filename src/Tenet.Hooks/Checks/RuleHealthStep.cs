using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Hooks.Checks;

/// <summary>
/// Rule health as the last step of a hook call (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.6-2, T4.10-1): the rules the call's
/// check touched are evaluated from the modes their rule files set, only when at least 200 ms of work time remain before
/// the stop point, and stopped before that point. A skip, a failure or an overrun is only logged, and a demotion it would
/// have applied waits for the next hook call or <c>tenet check</c>; each demotion applied is logged and returned, for the
/// caller to announce on a developer-facing output only (T4.10-5). The check's result stands whatever happens here.
/// </summary>
public sealed partial class RuleHealthStep
{
    /// <summary>The work time that must remain before the stop point for health to start (SPEC.md §3.3).</summary>
    public static readonly TimeSpan MinimumTimeLeft = TimeSpan.FromMilliseconds(200);

    // Health is stopped this long before the stop point, so the hook's result is written before the budget ends.
    private static readonly TimeSpan StepMargin = TimeSpan.FromMilliseconds(50);

    private readonly IRuleHealthService health;
    private readonly Func<TimeSpan> timeLeft;
    private readonly ILogger logger;

    /// <summary>
    /// Evaluates through <paramref name="health"/>; <paramref name="timeLeft"/> gives the work time left before the stop point
    /// (SPEC.md §3.3: about 200 ms before the budget ends).
    /// </summary>
    public RuleHealthStep(IRuleHealthService health, Func<TimeSpan> timeLeft, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(timeLeft);
        ArgumentNullException.ThrowIfNull(logger);
        this.health = health;
        this.timeLeft = timeLeft;
        this.logger = logger;
    }

    /// <summary>The demotions applied for the rules of <paramref name="fileModes"/>; none when skipped, failed or stopped.</summary>
    public async Task<IReadOnlyList<RuleDemotionNotice>> EvaluateAsync(
        IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileModes);
        if (fileModes.Count == 0)
        {
            return [];
        }

        var left = timeLeft();
        if (left < MinimumTimeLeft)
        {
            Skipped(logger, (long)left.TotalMilliseconds);
            return [];
        }

        using var stepLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stepLimit.CancelAfter(left - StepMargin);
        try
        {
            var evaluated = await health.EvaluateAsync(fileModes, stepLimit.Token).ConfigureAwait(false);
            if (!evaluated.IsSuccess)
            {
                Failed(logger, evaluated.Error.Message);
                return [];
            }

            foreach (var demotion in evaluated.Value)
            {
                Demoted(logger, demotion.Text);
            }

            return evaluated.Value;
        }
        catch (OperationCanceledException) when (stepLimit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            Stopped(logger);
            return [];
        }
    }

    [LoggerMessage(EventId = 151, Level = LogLevel.Warning, Message = "rule health was skipped: only {LeftMs} ms of work time were left")]
    private static partial void Skipped(ILogger logger, long leftMs);

    [LoggerMessage(EventId = 152, Level = LogLevel.Warning, Message = "rule health failed: {Reason}")]
    private static partial void Failed(ILogger logger, string reason);

    [LoggerMessage(EventId = 153, Level = LogLevel.Warning, Message = "rule health was stopped at the end of the work time")]
    private static partial void Stopped(ILogger logger);

    [LoggerMessage(EventId = 154, Level = LogLevel.Information, Message = "{Demotion}")]
    private static partial void Demoted(ILogger logger, string demotion);
}

using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Checks;

/// <summary>
/// Rule health as the last step of a hook call (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.6-2, T4.10-1, T4.6-h, T4.6-i): the
/// rules the call's check touched are evaluated from the modes their rule files set. It is a <see cref="HookFollowUp"/> run
/// by the hook's <see cref="HookStepRunner"/>, which alone decides whether it starts (not when the result is a block, only
/// with at least 200 ms left) and stops it; a demotion it would have applied waits for the next hook call or
/// <c>tenet check</c>. Each demotion applied is logged, and returned to pre-commit to announce on a developer-facing output
/// only (T4.10-5). The check's result stands whatever happens here.
/// </summary>
public sealed partial class RuleHealthStep
{
    /// <summary>The step's name in the log.</summary>
    public const string Name = "rule health";

    /// <summary>The work time that must remain before the stop point for health to start (SPEC.md §3.3).</summary>
    public static readonly TimeSpan MinimumTimeLeft = TimeSpan.FromMilliseconds(200);

    private readonly IRuleHealthService health;
    private readonly HookStepRunner steps;
    private readonly ILogger logger;

    /// <summary>Evaluates through <paramref name="health"/>, run by <paramref name="steps"/>.</summary>
    public RuleHealthStep(IRuleHealthService health, HookStepRunner steps, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(logger);
        this.health = health;
        this.steps = steps;
        this.logger = logger;
    }

    /// <summary>The later step of post-tool-use: it reads <paramref name="touched"/> when it runs, after the check.</summary>
    public HookFollowUp FollowUp(TouchedRules touched)
    {
        ArgumentNullException.ThrowIfNull(touched);
        return Step(() => touched.FileModes, _ => { });
    }

    /// <summary>
    /// The last step of pre-commit: the demotions applied for the rules of <paramref name="fileModes"/>; none when skipped,
    /// failed or stopped. <paramref name="blocking"/> is true when the commit is blocked.
    /// </summary>
    public async Task<IReadOnlyList<RuleDemotionNotice>> RunAsync(
        HookRequest request, IReadOnlyDictionary<string, RuleMode> fileModes, bool blocking, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileModes);
        if (fileModes.Count == 0)
        {
            return [];
        }

        IReadOnlyList<RuleDemotionNotice> applied = [];
        await steps.RunAsync(Step(() => fileModes, demotions => applied = demotions), request, blocking, cancellationToken).ConfigureAwait(false);
        return applied;
    }

    private HookFollowUp Step(Func<IReadOnlyDictionary<string, RuleMode>> fileModes, Action<IReadOnlyList<RuleDemotionNotice>> applied) =>
        new(Name, MinimumTimeLeft, async (_, cancellationToken) =>
        {
            var modes = fileModes();
            if (modes.Count == 0)
            {
                return Result.Success();
            }

            var evaluated = await health.EvaluateAsync(modes, cancellationToken).ConfigureAwait(false);
            if (!evaluated.IsSuccess)
            {
                return Result.Failure(evaluated.Error);
            }

            foreach (var demotion in evaluated.Value)
            {
                Demoted(logger, demotion.Text);
            }

            applied(evaluated.Value);
            return Result.Success();
        })
        {
            SkippedOnBlock = true,
        };

    [LoggerMessage(EventId = 154, Level = LogLevel.Information, Message = "{Demotion}")]
    private static partial void Demoted(ILogger logger, string demotion);
}

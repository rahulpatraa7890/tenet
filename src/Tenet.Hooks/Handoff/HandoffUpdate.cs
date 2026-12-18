using Microsoft.Extensions.Logging;
using Tenet.Core.Handoff;
using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Hooks.Handoff;

/// <summary>
/// The handoff step of the <c>post-tool-use</c> and <c>stop</c> hooks (SPEC.md §3.1, §3.3, §7.10; FR-14; DECISIONS W4-f
/// T5.4-1, T5.4-4, P5-3 e): builds the hook's own session's state from the database, saves it with the time from
/// <see cref="IClock"/>, then rewrites HANDOFF.md from every row. No lock: a parallel hook may leave a stale section, which
/// that session's next hook fixes. No LLM call and no git process.
/// </summary>
public sealed partial class HandoffUpdate
{
    /// <summary>The least work time that must remain for the step to start (SPEC.md §3.3).</summary>
    public static readonly TimeSpan MinimumTimeLeft = TimeSpan.FromMilliseconds(300);

    private readonly IHandoffStateBuilder builder;
    private readonly IHandoffStore store;
    private readonly IHandoffWriter writer;
    private readonly IClock clock;
    private readonly ILogger<HandoffUpdate> logger;

    /// <summary>Creates the step over the given builder, store and writer.</summary>
    public HandoffUpdate(IHandoffStateBuilder builder, IHandoffStore store, IHandoffWriter writer, IClock clock, ILogger<HandoffUpdate> logger)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        this.builder = builder;
        this.store = store;
        this.writer = writer;
        this.clock = clock;
        this.logger = logger;
    }

    /// <summary>
    /// Saves the handoff of <paramref name="request"/>'s session and writes HANDOFF.md; a request that is not an AI tool's
    /// does nothing. Fails with the first step's error (DatabaseBusy, KeyFormatInvalid, or the file's error), and later
    /// steps do not run then.
    /// </summary>
    public async Task<Result> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request is not AgentHookRequest agent)
        {
            return Result.Success();
        }

        var state = await builder.BuildAsync(agent.SessionId, cancellationToken).ConfigureAwait(false);
        if (!state.IsSuccess)
        {
            return Result.Failure(state.Error);
        }

        var saved = await store.SaveAsync(state.Value, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        return saved.IsSuccess ? await writer.WriteAsync(cancellationToken).ConfigureAwait(false) : saved;
    }

    /// <summary>
    /// The <see cref="HookWork"/> that runs <paramref name="work"/> (the capture) and then this step, whatever the capture's
    /// result, but only when <paramref name="timeLeft"/>, read after the work, gives at least <see cref="MinimumTimeLeft"/>
    /// before the point where Tenet stops its work (SPEC.md §3.3), and only when the work's result is not a block: a slow
    /// handoff (SQLite ignores cancellation) must never turn a block into a fail-open exit (owner, 2026-12-18). A skip, a
    /// failure or a stop by a lowered <c>checks.timeout_ms</c> (<see cref="OperationCanceledException"/>) is only logged:
    /// the hook keeps <paramref name="work"/>'s result (DECISIONS W4-f T4.6-2, T5.4-a6).
    /// </summary>
    public HookWork After(HookWork work, Func<TimeSpan> timeLeft)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(timeLeft);
        return async (request, cancellationToken) =>
        {
            var result = await work(request, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess && result.Value.HasBlockModeViolation)
            {
                SkippedForBlock(logger);
                return result;
            }

            if (timeLeft() < MinimumTimeLeft)
            {
                Skipped(logger, MinimumTimeLeft.TotalMilliseconds);
                return result;
            }

            try
            {
                var handoff = await RunAsync(request, cancellationToken).ConfigureAwait(false);
                if (!handoff.IsSuccess)
                {
                    Failed(logger, handoff.Error.Message);
                }
            }
            catch (OperationCanceledException)
            {
                Stopped(logger);
            }

            return result;
        };
    }

    [LoggerMessage(EventId = 160, Level = LogLevel.Warning, Message = "The handoff was not updated: {Reason}")]
    private static partial void Failed(ILogger logger, string reason);

    [LoggerMessage(EventId = 161, Level = LogLevel.Warning,
        Message = "The handoff was not updated: less than {MinimumMs} ms of the hook's time was left; the session's next hook updates it.")]
    private static partial void Skipped(ILogger logger, double minimumMs);

    [LoggerMessage(EventId = 162, Level = LogLevel.Warning,
        Message = "The handoff was not updated: the hook ran out of time; the session's next hook updates it.")]
    private static partial void Stopped(ILogger logger);

    [LoggerMessage(EventId = 163, Level = LogLevel.Warning,
        Message = "The handoff was not updated: the hook's result is a block, which comes first; the session's next hook updates it.")]
    private static partial void SkippedForBlock(ILogger logger);
}

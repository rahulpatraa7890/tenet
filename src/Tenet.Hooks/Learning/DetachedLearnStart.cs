using Microsoft.Extensions.Logging;
using Tenet.Core.Hooks;
using Tenet.Core.Processes;

namespace Tenet.Hooks.Learning;

/// <summary>
/// Starts <c>tenet learn</c> detached after the Stop and post-commit hooks' own work (SPEC.md §3.1; R-ARCH-5; DECISIONS
/// P2-32 (e)): only when <c>learning.auto</c> is on and that work succeeded; from the repository root; and a start that
/// fails is only logged, so the hook's outcome never changes (fail open). The hook itself makes no LLM call and reads no
/// user config.
/// </summary>
public sealed partial class DetachedLearnStart
{
    private static readonly string[] LearnArguments = ["learn"];

    private readonly IDetachedTenetStarter starter;
    private readonly string repoRoot;
    private readonly bool auto;
    private readonly ILogger<DetachedLearnStart> logger;

    /// <summary>
    /// Creates the start for the repository at <paramref name="repoRoot"/>; <paramref name="auto"/> is its
    /// <c>learning.auto</c>.
    /// </summary>
    public DetachedLearnStart(IDetachedTenetStarter starter, string repoRoot, bool auto, ILogger<DetachedLearnStart> logger)
    {
        ArgumentNullException.ThrowIfNull(starter);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(logger);
        this.starter = starter;
        this.repoRoot = repoRoot;
        this.auto = auto;
        this.logger = logger;
    }

    /// <summary>The <see cref="HookWork"/> that runs <paramref name="work"/> and then, when it succeeded, starts learn.</summary>
    public HookWork After(HookWork work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return async (request, cancellationToken) =>
        {
            var result = await work(request, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess && auto)
            {
                Start(cancellationToken);
            }

            return result;
        };
    }

    // DECISIONS P2-32 (h): a hook whose time is up starts nothing; a start that fails or throws is logged, and the hook
    // keeps its own result. The exceptions are those Process.Start documents, not a catch-all (R-CODE-6).
    private void Start(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            StartSkipped(logger);
            return;
        }

        try
        {
            var started = starter.StartDetached(LearnArguments, repoRoot);
            if (!started.IsSuccess)
            {
                StartFailed(logger, started.Error.Message);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException
            or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            StartFailed(logger, exception.Message);
        }
    }

    [LoggerMessage(EventId = 90, Level = LogLevel.Warning,
        Message = "The hook could not start tenet learn in the background ({Reason}); the hook went on. Run tenet learn yourself.")]
    private static partial void StartFailed(ILogger logger, string reason);

    [LoggerMessage(EventId = 91, Level = LogLevel.Warning,
        Message = "The hook ran out of time before it could start tenet learn in the background; run tenet learn yourself.")]
    private static partial void StartSkipped(ILogger logger);
}

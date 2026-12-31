using System.Collections.Frozen;
using System.Diagnostics;
using Tenet.Core.Config;
using Tenet.Core.Hooks;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Hooks;
using Tenet.Hooks.Bypass;
using Tenet.Hooks.Checks;
using Tenet.Hooks.ClaudeCode;
using Tenet.Hooks.Git;

namespace Tenet.Cli;

/// <summary>
/// The slim object graph for <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (R-PAT-11, R-PERF-1): no command-line parser tree
/// and no Generic Host, so the hook starts in under 100 ms. Tenet keeps its own budget, counted from program start, and
/// every outcome is output that never blocks the calling tool (SPEC.md §3.3, §4.2).
/// </summary>
internal static class HookCompositionRoot
{
    private const string Verb = "hook";

    // Exit 0 is the one code no tool treats as "block" (SPEC.md §4.2): the last resort when nothing better is known.
    private const int LastResortExitCode = 0;

    private static readonly string[] HelpWords = ["--help", "-h", "-?"];

    // SPEC.md §3.3: the budget is 2 s from the first statement of the program. The work stops about 200 ms before that,
    // so Tenet writes its output and exits on its own; the main-thread watchdog ends the process 100 ms before.
    private static readonly TimeSpan WorkDeadline = TimeSpan.FromMilliseconds(1_800);
    private static readonly TimeSpan WatchdogDeadline = TimeSpan.FromMilliseconds(1_900);
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(1);
    private static readonly TimeSpan StopMargin = TimeSpan.FromMilliseconds(200);

    // SPEC.md §3.3 (DECISIONS W4-f T4.6-2): capture after the check starts only with at least 300 ms of work time left.
    private static readonly TimeSpan CaptureMinimumTimeLeft = TimeSpan.FromMilliseconds(300);

    // checks.timeout_ms at its default is the 2 s budget itself (SPEC.md §5.2).
    private const int DefaultTimeoutMs = 2_000;

    // SPEC.md §5.7: hook connections wait 250 ms for a lock; a git process can take at most the whole hook budget.
    private static readonly TimeSpan HookBusyTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaximumHookTime = TimeSpan.FromSeconds(2);

    // SPEC.md §5.7 (owner decision 2026-11-26): the git-tracked database check starts git processes, so among the hooks
    // only session-start and post-commit run it; post-tool-use, stop and model-switch keep the link check only.
    private static readonly FrozenSet<HookEvent> TrackedCheckEvents = new[] { HookEvent.SessionStart, HookEvent.PostCommit }.ToFrozenSet();

    // Events whose work needs only the repo config: they open no database or log and start no git process, so a command
    // about to run is judged in milliseconds and nothing is written (SPEC.md §7.16).
    private static readonly FrozenSet<HookEvent> ConfigOnlyEvents = new[] { HookEvent.PreToolUse }.ToFrozenSet();

    /// <summary>True when <paramref name="args"/> is a <c>tenet hook</c> call.</summary>
    public static bool Handles(IReadOnlyList<string> args) => args.Count > 0 && args[0] == Verb;

    /// <summary>
    /// Runs the hook named by <paramref name="args"/> on stdin from <paramref name="openInput"/> and returns the exit code.
    /// <paramref name="startTimestamp"/> is the <see cref="Stopwatch"/> timestamp of program start. Never throws.
    /// </summary>
    public static int Run(
        IReadOnlyList<string> args,
        long startTimestamp,
        Func<Stream> openInput,
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory)
    {
        var elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        var settings = new HookSettings(
            WorkBudget(elapsed),
            MaximumHookTime,
            new TimeoutProcessRunner(new SystemProcessRunner(), MaximumHookTime),
            new PathExecutableLocator(new ProcessEnvironmentVariables()),
            startTimestamp,
            new SystemProcessRunner(),
            BundledAstGrep.Beside(AppContext.BaseDirectory),
            new ProcessEnvironmentVariables(),
            Stopwatch.GetTimestamp());
        return Guard(() => RunAsync(args, openInput, output, error, workingDirectory, settings), WatchdogLimit(elapsed));
    }

    /// <summary>
    /// Runs the hook with the given <paramref name="workBudget"/> and <paramref name="watchdogLimit"/>, which may be longer
    /// than a real hook's: tests of what a hook does pass generous limits, so their outcome does not depend on how loaded
    /// the machine is. <c>checks.timeout_ms</c> below its 2,000 ms default still lowers the budget, counted from this call.
    /// Git runs through <paramref name="gitRunner"/> when given (tests count its processes). A detached <c>tenet learn</c> is started
    /// only through <paramref name="learnStarter"/>: without one (tests), none is started. Pre-commit reads
    /// <c>TENET_BYPASS</c> and <c>CLAUDECODE</c> from <paramref name="environment"/>, else from the process.
    /// </summary>
    internal static int Run(
        IReadOnlyList<string> args,
        TimeSpan workBudget,
        TimeSpan watchdogLimit,
        Func<Stream> openInput,
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        IProcessRunner? gitRunner = null,
        IDetachedTenetStarter? learnStarter = null,
        IEnvironmentVariables? environment = null)
    {
        var settings = new HookSettings(
            workBudget,
            workBudget > MaximumHookTime ? workBudget : MaximumHookTime,
            gitRunner ?? new TimeoutProcessRunner(new SystemProcessRunner(), MaximumHookTime),
            new PathExecutableLocator(new ProcessEnvironmentVariables()),
            Stopwatch.GetTimestamp(),
            learnStarter,
            BundledAstGrep.Beside(AppContext.BaseDirectory),
            environment ?? new ProcessEnvironmentVariables(),
            Stopwatch.GetTimestamp());
        return Guard(() => RunAsync(args, openInput, output, error, workingDirectory, settings), watchdogLimit);
    }

    /// <summary>The time left for the hook's work when <paramref name="elapsed"/> has passed since program start.</summary>
    internal static TimeSpan WorkBudget(TimeSpan elapsed) => Left(WorkDeadline, elapsed);

    /// <summary>
    /// The time left for the hook's work under the repository's <c>checks.timeout_ms</c> (SPEC.md §3.3, §5.2), which may
    /// only lower the budget: the work stops <see cref="StopMargin"/> before it ends, counted from program start. Zero
    /// when no time is left: the work then does not start at all.
    /// </summary>
    internal static TimeSpan ConfiguredWorkBudget(int timeoutMs, TimeSpan elapsed)
    {
        var left = TimeSpan.FromMilliseconds(timeoutMs) - StopMargin - elapsed;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>The time left before the watchdog ends the hook when <paramref name="elapsed"/> has passed since program start.</summary>
    internal static TimeSpan WatchdogLimit(TimeSpan elapsed) => Left(WatchdogDeadline, elapsed);

    /// <summary>
    /// Runs <paramref name="hook"/> on the thread pool and waits for it on the calling (main) thread for at most
    /// <paramref name="limit"/>. A hook that throws, faults or runs past the limit exits 0.
    /// </summary>
    internal static int Guard(Func<Task<int>> hook, TimeSpan limit)
    {
        try
        {
            var run = Task.Run(hook);

            // The watchdog is a kernel wait on this thread: it needs no thread-pool thread or timer, so it ends the hook
            // even when the pool is starved or blocked. It is the one blocking wait in Tenet, here at the top of the hook.
            if (!((IAsyncResult)run).AsyncWaitHandle.WaitOne(limit))
            {
                return LastResortExitCode;
            }

            // The task has finished, so this does not block; it returns the exit code or rethrows the hook's failure.
            return run.GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // R-CODE-6: the last-resort catch of the hook branch. Whatever escaped (stdin or the console failing, a bug
            // outside the entry point) must not break the user's AI tool or block a commit.
            return LastResortExitCode;
        }
    }

    private static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        Func<Stream> openInput,
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        HookSettings settings)
    {
        var registry = new HookAdapterRegistry([new ClaudeCodeHookAdapter(), new GitHookAdapter()]);
        var usage = $"usage: tenet hook <{string.Join('|', registry.Tools)}> <event>";

        // SPEC.md §4.2: --help and an empty call exit 0 with a one-line message, never the usage exit 2.
        if (args.Skip(1).Any(arg => HelpWords.Contains(arg, StringComparer.Ordinal)))
        {
            return await WriteAsync(new HookOutput(0, $"tenet: {usage}\n", ""), output, error).ConfigureAwait(false);
        }

        if (args.Count < 2)
        {
            return await WriteAsync(new HookOutput(0, "", $"tenet: {usage}\n"), output, error).ConfigureAwait(false);
        }

        var adapter = registry.Find(args[1]);
        if (!adapter.IsSuccess)
        {
            // No adapter knows this tool's exit codes, so the exit is 0 (SPEC.md §4.2).
            var reason = adapter.Error.Message.TrimEnd('.');
            return await WriteAsync(new HookOutput(0, "", $"tenet: hook skipped: {reason}; {usage}\n"), output, error).ConfigureAwait(false);
        }

        // The event comes from the command word (SPEC.md §4.2); anything but `hook <tool> <event>` is an unknown event,
        // which the tool's adapter fails open.
        var hookEvent = args.Count == 3 ? args[2] : "";

        var entryPoint = new HookEntryPoint(
            adapter.Value, (request, cancellationToken) => CaptureAsync(request, settings, cancellationToken), settings.Budget, settings.MaximumBudget);
        using var input = openInput();
        var result = await entryPoint.RunAsync(hookEvent, input, workingDirectory(), CancellationToken.None).ConfigureAwait(false);
        return await WriteAsync(result, output, error).ConfigureAwait(false);
    }

    /// <summary>
    /// The work of every hook call (SPEC.md §3.1, §7.1): find the repository from the call's folder (one without
    /// <c>.tenet/</c> is left alone), build its graph, and run the event's work within <c>checks.timeout_ms</c>. An event
    /// whose work needs only the repo config (<see cref="ConfigOnlyEvents"/>) opens no database, log or git process.
    /// </summary>
    private static async Task<Result<HookResponse>> CaptureAsync(HookRequest request, HookSettings settings, CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(request.WorkingDirectory) is not { } repoRoot)
        {
            return Result<HookResponse>.Success(HookResponse.Nothing);
        }

        if (ConfigOnlyEvents.Contains(request.Event))
        {
            var config = new YamlRepoConfig(repoRoot).Load();
            return config.IsSuccess
                ? await WithinConfiguredBudgetAsync(request, _ => ConfigOnlyRouter(config.Value), config.Value.Checks.TimeoutMs, settings, cancellationToken)
                    .ConfigureAwait(false)
                : Result<HookResponse>.Failure(config.Error);
        }

        var opened = await RepositoryGraph.OpenAsync(
            repoRoot, HookBusyTimeout, settings.GitRunner, settings.Executables, TrackedCheckEvents.Contains(request.Event), cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return Result<HookResponse>.Failure(opened.Error);
        }

        using var graph = opened.Value;
        return await WithinConfiguredBudgetAsync(
            request, timeLeft => Router(graph, settings, timeLeft), graph.Config.Checks.TimeoutMs, settings, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the work of <paramref name="routerFor"/> for <paramref name="request"/> within <c>checks.timeout_ms</c> (SPEC.md
    /// §3.3, §5.2). The router is built with the function that gives the work time left under that budget.
    /// </summary>
    private static async Task<Result<HookResponse>> WithinConfiguredBudgetAsync(
        HookRequest request, Func<Func<TimeSpan>, HookEventRouter> routerFor, int timeoutMs, HookSettings settings, CancellationToken cancellationToken)
    {
        using var configured = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // The work time left before the stop point (SPEC.md §3.3): the hook's budget, lowered by checks.timeout_ms.
        Func<TimeSpan> timeLeft = () => settings.Budget - Stopwatch.GetElapsedTime(settings.BudgetTimestamp);
        if (timeoutMs < DefaultTimeoutMs)
        {
            // checks.timeout_ms may only lower the budget (SPEC.md §3.3, §5.2); at its default the budget already applies.
            // With no time left the work does not start, so the outcome never depends on how fast the machine is.
            var budget = ConfiguredWorkBudget(timeoutMs, Stopwatch.GetElapsedTime(settings.StartTimestamp));
            if (budget == TimeSpan.Zero)
            {
                return Result<HookResponse>.Failure(TimedOut(timeoutMs));
            }

            configured.CancelAfter(budget);
            var budgetLeft = timeLeft;
            var configuredAt = Stopwatch.GetTimestamp();
            timeLeft = () => Min(budgetLeft(), budget - Stopwatch.GetElapsedTime(configuredAt));
        }

        try
        {
            return await routerFor(timeLeft).RunAsync(request, configured.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (configured.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return Result<HookResponse>.Failure(TimedOut(timeoutMs));
        }
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static Error TimedOut(int timeoutMs) => new(
        ErrorCode.Timeout,
        FormattableString.Invariant($"it did not finish within checks.timeout_ms ({timeoutMs} ms); nothing more was done."));

    // SPEC.md §3.1: each event's work. Post-tool-use checks the edit first, then captures when at least 300 ms of work time
    // remain (SPEC.md §3.3; DECISIONS W4-f T4.6-2), and evaluates rule health last when at least 200 ms remain (T4.10-1)
    // and the result is not a block (T4.6-i); capture is skipped on a block too (T4.6-j), and the next hook of the session
    // ingests the lines it left; all later steps go through one HookStepRunner;
    // the handoff (T5.4, 300 ms, before rule health) is added by its task. Pre-commit checks the staged selection of
    // tenet check --staged, then evaluates rule health the same way (T4.6-h, T4.6-i). Stop and post-commit then start `tenet learn`
    // detached when learning.auto is on (DECISIONS P2-32 (e)); without a starter (tests) they do not.
    private static HookEventRouter Router(RepositoryGraph graph, HookSettings settings, Func<TimeSpan> timeLeft)
    {
        HookWork stop = graph.Session.RunAsync;
        HookWork postCommit = graph.PostCommit.RunAsync;
        if (settings.LearnStarter is { } learnStarter)
        {
            var learn = graph.LearnStart(learnStarter);
            stop = learn.After(stop);
            postCommit = learn.After(postCommit);
        }

        // The checks are built only for the event that runs them; the rules a check touched go to rule health, run last.
        HookWork postToolUse = (request, cancellationToken) =>
        {
            var touched = new TouchedRules();
            var steps = graph.StepRunner(timeLeft);
            return new PostToolUseWork(
                    graph.EditCheck(settings.AstGrep, MaximumHookTime, touched).RunAsync,
                    [
                        new HookFollowUp("capture", CaptureMinimumTimeLeft, (step, token) => CaptureOnlyAsync(graph, step, token))
                        {
                            SkippedOnBlock = true,
                        },
                        graph.HealthStep(steps).FollowUp(touched),
                    ],
                    steps)
                .RunAsync(request, cancellationToken);
        };
        HookWork preCommit = (request, cancellationToken) =>
            graph.PreCommit(settings.AstGrep, MaximumHookTime, settings.Environment, graph.HealthStep(graph.StepRunner(timeLeft)))
                .RunAsync(request, cancellationToken);

        return new HookEventRouter(new Dictionary<HookEvent, HookWork>
        {
            [HookEvent.SessionStart] = graph.Session.RunAsync,
            [HookEvent.ModelSwitch] = graph.Session.RunAsync,
            [HookEvent.PostToolUse] = postToolUse,
            [HookEvent.Stop] = stop,
            [HookEvent.PreCommit] = preCommit,
            [HookEvent.PostCommit] = postCommit,
        });
    }

    // SPEC.md §7.16: pre-tool-use only reads the shell command and the repo config's hooks.bypass_guard.
    private static HookEventRouter ConfigOnlyRouter(RepoConfig config) =>
        new(new Dictionary<HookEvent, HookWork>
        {
            [HookEvent.PreToolUse] = new BypassGuard(config.Hooks.BypassGuard).RunAsync,
        });

    private static async Task<Result> CaptureOnlyAsync(RepositoryGraph graph, HookRequest request, CancellationToken cancellationToken)
    {
        var captured = await graph.Session.RunAsync(request, cancellationToken).ConfigureAwait(false);
        return captured.IsSuccess ? Result.Success() : Result.Failure(captured.Error);
    }

    private static async Task<int> WriteAsync(HookOutput result, TextWriter output, TextWriter error)
    {
        try
        {
            await output.WriteAsync(result.StandardOutput).ConfigureAwait(false);
            await output.FlushAsync().ConfigureAwait(false);
            await error.WriteAsync(result.StandardError).ConfigureAwait(false);
            await error.FlushAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The tool stopped reading (it timed out or exited). Nothing can be shown; the exit code still applies.
        }

        return result.ExitCode;
    }

    private static TimeSpan Left(TimeSpan deadline, TimeSpan elapsed)
    {
        var left = deadline - elapsed;
        return left < Shortest ? Shortest : left;
    }
}

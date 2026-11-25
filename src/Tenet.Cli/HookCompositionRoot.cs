using System.Diagnostics;
using Tenet.Core.Hooks;
using Tenet.Hooks;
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
        return Run(args, WorkBudget(elapsed), WatchdogLimit(elapsed), openInput, output, error, workingDirectory);
    }

    /// <summary>
    /// Runs the hook with the given <paramref name="workBudget"/> and <paramref name="watchdogLimit"/>; tests pass their own
    /// limits so their outcome does not depend on how loaded the machine is.
    /// </summary>
    internal static int Run(
        IReadOnlyList<string> args,
        TimeSpan workBudget,
        TimeSpan watchdogLimit,
        Func<Stream> openInput,
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory) =>
        Guard(() => RunAsync(args, openInput, output, error, workingDirectory, workBudget), watchdogLimit);

    /// <summary>The time left for the hook's work when <paramref name="elapsed"/> has passed since program start.</summary>
    internal static TimeSpan WorkBudget(TimeSpan elapsed) => Left(WorkDeadline, elapsed);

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
        TimeSpan budget)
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

        // TODO(T1.13): lower the budget to checks.timeout_ms of the repo config (SPEC.md §5.2) once the repository is found.
        var entryPoint = new HookEntryPoint(adapter.Value, NoWorkYet, budget);
        using var input = openInput();
        var result = await entryPoint.RunAsync(hookEvent, input, workingDirectory(), CancellationToken.None).ConfigureAwait(false);
        return await WriteAsync(result, output, error).ConfigureAwait(false);
    }

    // The events do nothing yet: T1.13 adds capture for each event in place of this.
    private static Task<HookResponse> NoWorkYet(HookRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(HookResponse.Nothing);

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

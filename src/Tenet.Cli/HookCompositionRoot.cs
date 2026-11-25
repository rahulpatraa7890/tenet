using Tenet.Core.Hooks;
using Tenet.Hooks;
using Tenet.Hooks.ClaudeCode;
using Tenet.Hooks.Git;

namespace Tenet.Cli;

/// <summary>
/// The slim object graph for <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (R-PAT-11, R-PERF-1): no command-line parser tree
/// and no Generic Host, so the hook starts in under 100 ms. Every outcome is fail-open output for the calling tool.
/// </summary>
internal static class HookCompositionRoot
{
    private const string Verb = "hook";

    // SPEC.md §3.3: Tenet's own budget for one hook call, besides the timeout in the hook entry.
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    /// <summary>True when <paramref name="args"/> is a <c>tenet hook</c> call.</summary>
    public static bool Handles(IReadOnlyList<string> args) => args.Count > 0 && args[0] == Verb;

    /// <summary>Runs the hook named by <paramref name="args"/> on <paramref name="input"/> (stdin) and returns the exit code.</summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter output,
        TextWriter error,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var registry = new HookAdapterRegistry([new ClaudeCodeHookAdapter(), new GitHookAdapter()]);

        var adapter = registry.Find(args.Count > 1 ? args[1] : "");
        if (!adapter.IsSuccess)
        {
            // No adapter knows this tool's exit codes. Exit 0 is the one code no tool treats as "block" (SPEC.md §4.2).
            return await WriteAsync(new HookOutput(0, "", $"tenet: hook skipped: {adapter.Error.Message}\n"), output, error).ConfigureAwait(false);
        }

        // Anything but exactly `hook <tool> <event>` is an unknown event, which the tool's adapter fails open.
        var hookEvent = args.Count == 3 ? args[2] : "";
        var entryPoint = new HookEntryPoint(adapter.Value, NoWorkYet, Budget);
        var result = await entryPoint.RunAsync(hookEvent, input, workingDirectory, cancellationToken).ConfigureAwait(false);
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
}

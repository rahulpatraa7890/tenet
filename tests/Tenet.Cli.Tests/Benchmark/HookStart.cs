using System.Text;
using static Tenet.Cli.Tests.Capture.SyntheticTranscript;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// How the hook start is measured (SPEC.md §7.23; DECISIONS W4-f T4.12-2): a post-tool-use call in a folder with no
/// <c>.tenet</c>, 20 timed runs after 2 warm-up runs, p95 under 100 ms. On macOS the program is started by
/// <see cref="PosixSpawnLauncher"/>, elsewhere by <see cref="TimedTenet"/>. The program is a parameter so a test can prove
/// that a slow one fails.
/// </summary>
internal sealed class HookStart(string executable, string emptyFolder)
{
    private const int WarmUpRuns = 2;
    private const int TimedRuns = 20;
    private static readonly TimeSpan Target = TimeSpan.FromMilliseconds(100);

    /// <summary>The timed runs. Each must exit 0 and print nothing, as SPEC.md §3 requires.</summary>
    public Task<Timings> MeasureAsync(CancellationToken cancellationToken)
    {
        string[] args = ["hook", "claude-code", "post-tool-use"];
        var payload = Encoding.UTF8.GetBytes(
            "{\"session_id\":\"8506cba0-dc2b-4887-9581-6f49ac931a35\",\"transcript_path\":" + Json(Path.Combine(emptyFolder, "t.jsonl"))
            + ",\"cwd\":" + Json(emptyFolder) + ",\"hook_event_name\":\"PostToolUse\",\"tool_name\":\"Write\"}");
        var tenet = new TimedTenet(executable, emptyFolder);

        return Timings.MeasureAsync(WarmUpRuns, TimedRuns, async () =>
        {
            var run = OperatingSystem.IsMacOS()
                ? tenet.RunSpawned(args, payload, emptyFolder, cancellationToken)
                : await tenet.RunAsync(args, payload, emptyFolder, cancellationToken);
            Assert.Equal((0, "", ""), (run.ExitCode, run.Stdout, run.Stderr));
            return run.Elapsed;
        });
    }

    /// <summary>Fails the test when the p95 is not under the target.</summary>
    public static void AssertUnderTarget(Timings timings) =>
        Assert.True(timings.P95 < Target, $"hook start: {timings.Summary}; the target is a p95 under 100 ms.");
}

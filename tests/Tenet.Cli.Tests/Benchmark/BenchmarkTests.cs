using System.Text;
using static Tenet.Cli.Tests.Capture.SyntheticTranscript;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The time targets of FR-10 and R-PERF-1 measured on the native AOT <c>tenet</c> (SPEC.md §7.23; DECISIONS W4-f
/// T4.12-2): <c>tenet check --changed</c> on the benchmark fixture and <c>tenet hook claude-code post-tool-use</c> on one
/// of its edited files, each with a p95 under 2 s over 20 timed runs after 2 warm-up runs; and the hook start, a call in
/// a folder with no <c>.tenet</c>, with a p95 under 100 ms over 20 runs, also after 2 warm-up runs, which read the freshly
/// published executable from disk as the HookProcess tests do. Each test prints its numbers to the test log. A test over
/// its target fails; it is never retried (R-TEST-8).
/// </summary>
[Trait("Category", BenchmarkCollection.Category)]
[Collection(BenchmarkCollection.Name)]
public sealed class BenchmarkTests(BenchmarkRepository benchmark) : IClassFixture<BenchmarkRepository>, IDisposable
{
    private const int WarmUpRuns = 2;
    private const int TimedRuns = 20;
    private static readonly TimeSpan CheckTarget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HookStartTarget = TimeSpan.FromMilliseconds(100);

    private readonly string emptyFolder = Directory.CreateTempSubdirectory("tenet-tests-benchmark-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(emptyFolder, recursive: true);

    // SPEC.md §10 FR-10: the 2 s target holds on the benchmark fixture. Every run reports the 20 warn hits, one in each
    // changed file (the text output lists the first 10 and counts the rest, SPEC.md §4.3).
    [Fact]
    public async Task FR10_CheckChanged_OnTheBenchmarkFixture_HasAP95Under2Seconds()
    {
        var tenet = Tenet();
        var root = benchmark.Repository.Root;

        var timings = await MeasureAsync(async () =>
        {
            var run = await tenet.RunAsync(["check", "--changed"], [], root, Token);
            Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}\n{run.Stdout}{run.Stderr}");
            Assert.StartsWith("tenet: 20 rules broken\n", run.Stdout, StringComparison.Ordinal);
            return run.Elapsed;
        });

        Report("tenet check --changed", timings);
        Assert.True(timings.P95 < CheckTarget, $"tenet check --changed: {timings.Summary}; the target is a p95 under 2,000 ms.");
    }

    // R-PERF-1 and SPEC.md §7.23: the post-tool-use hook on one edited file finishes within 2 s. Before each run one more
    // Write of that file is added to the transcript, so every call has a new line to read, as in a real session.
    [Fact]
    public async Task FR10_PostToolUseHook_OnOneEditedFile_HasAP95Under2Seconds()
    {
        var tenet = Tenet();
        var repository = benchmark.Repository;
        var edited = BenchmarkRepository.Fixture.ChangedFiles[0];
        var path = Path.Combine(repository.Root, edited.Path);
        var payload = repository.Payload(
            "PostToolUse", ",\"tool_name\":\"Write\",\"tool_input\":{\"file_path\":" + Json(path) + ",\"content\":" + Json(edited.Content) + "}");
        File.WriteAllText(repository.TranscriptPath, User("Add the new checks to " + edited.Path + ".", 0));
        var second = 0;

        var timings = await MeasureAsync(async () =>
        {
            File.AppendAllText(repository.TranscriptPath, Write(path, edited.Content, ++second));
            var run = await tenet.RunAsync(["hook", "claude-code", "post-tool-use"], payload, repository.Root, Token);
            Assert.Equal((0, "", ""), (run.ExitCode, run.Stdout, run.Stderr));
            return run.Elapsed;
        });

        Report("tenet hook claude-code post-tool-use", timings);
        Assert.True(timings.P95 < CheckTarget, $"post-tool-use: {timings.Summary}; the target is a p95 under 2,000 ms.");
    }

    // R-PERF-1: the hook starts in under 100 ms. A call in a folder with no .tenet does nothing and exits 0 at once
    // (SPEC.md §3), so its whole run is the start.
    [Fact]
    public async Task HookStart_InAFolderWithNoTenet_HasAP95Under100Milliseconds()
    {
        var tenet = Tenet();
        var payload = Encoding.UTF8.GetBytes(
            "{\"session_id\":\"8506cba0-dc2b-4887-9581-6f49ac931a35\",\"transcript_path\":" + Json(Path.Combine(emptyFolder, "t.jsonl"))
            + ",\"cwd\":" + Json(emptyFolder) + ",\"hook_event_name\":\"PostToolUse\",\"tool_name\":\"Write\"}");

        var timings = await MeasureAsync(async () =>
        {
            var run = await tenet.RunAsync(["hook", "claude-code", "post-tool-use"], payload, emptyFolder, Token);
            Assert.Equal((0, "", ""), (run.ExitCode, run.Stdout, run.Stderr));
            return run.Elapsed;
        });

        Report("hook start (no .tenet)", timings);
        Assert.True(timings.P95 < HookStartTarget, $"hook start: {timings.Summary}; the target is a p95 under 100 ms.");
        Assert.False(Directory.Exists(Path.Combine(emptyFolder, ".tenet")));
    }

    private static async Task<Timings> MeasureAsync(Func<Task<TimeSpan>> run)
    {
        for (var i = 0; i < WarmUpRuns; i++)
        {
            await run();
        }

        var runs = new List<TimeSpan>();
        for (var i = 0; i < TimedRuns; i++)
        {
            runs.Add(await run());
        }

        return new Timings(runs);
    }

    private static void Report(string what, Timings timings) =>
        TestContext.Current.TestOutputHelper?.WriteLine($"benchmark: {what} on {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}: {timings.Summary}");

    private TimedTenet Tenet() => new(HookProcessExecutable.FullPath(), emptyFolder);
}

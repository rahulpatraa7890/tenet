using System.Runtime.Versioning;
using System.Text;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>TEMPORARY: the hook start on macOS by the old and the new launcher, side by side; removed after one CI run.</summary>
[SupportedOSPlatform("macos")]
[Trait("Category", BenchmarkCollection.Category)]
[Collection(BenchmarkCollection.Name)]
public sealed class ZzLauncherComparison : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("tenet-tests-compare-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task Compare()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only.");
        var token = TestContext.Current.CancellationToken;
        string[] args = ["hook", "claude-code", "post-tool-use"];
        var payload = Encoding.UTF8.GetBytes(
            $"{{\"session_id\":\"8506cba0-dc2b-4887-9581-6f49ac931a35\",\"transcript_path\":\"{folder}/t.jsonl\",\"cwd\":\"{folder}\",\"hook_event_name\":\"PostToolUse\",\"tool_name\":\"Write\"}}");
        var tenet = new TimedTenet(HookProcessExecutable.FullPath(), folder);
        var nothing = new TimedTenet("/usr/bin/true", folder);
        for (var block = 1; block <= 8; block++)
        {
            var old = "";
            var spawned = "";
            foreach (var isOld in block % 2 == 1 ? new[] { true, false } : [false, true])
            {
                var timings = await Timings.MeasureAsync(2, 20, async () => Checked(
                    isOld ? await tenet.RunAsync(args, payload, folder, token) : tenet.RunSpawned(args, payload, folder, token)));
                (old, spawned) = isOld ? (timings.Summary, spawned) : (old, timings.Summary);
            }

            var floor = await Timings.MeasureAsync(2, 20, () => Task.FromResult(Checked(nothing.RunSpawned(args, payload, folder, token))));
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"COMPARE block {block}: old {old} | new {spawned} | new, /usr/bin/true {floor.Summary}");
        }
    }

    private static TimeSpan Checked(TimedRun run)
    {
        Assert.Equal((0, "", ""), (run.ExitCode, run.Stdout, run.Stderr));
        return run.Elapsed;
    }
}

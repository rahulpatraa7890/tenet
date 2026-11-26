using System.Text;
using Tenet.Cli.Init;
using Tenet.Cli.Uninstall;
using Tenet.Core.Init;

namespace Tenet.Cli.Tests.Uninstall;

// .claude/settings.json comes from the repository, so a large one must not hang `tenet uninstall` (T1.17 review: removal
// re-parsed the file for every entry of every plan, 48 s for 4,000 entries). Removal grows no faster than the file.
// Time is the process's CPU time, measured alone in its collection, small and large files in turns over the same
// volume of text, as in YamlOutlineSizeTests.
[Collection(CpuTimingCollection.Name)]
public sealed class ClaudeSettingsRemovalSizeTests : IDisposable
{
    private const int SmallGroups = 1_000;
    private const int LargeGroups = 4_000;
    private const int SmallPerLarge = LargeGroups / SmallGroups;
    private const int Runs = 3;
    private const int MaxGrowth = 8;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(50);

    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-size-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task FR20_SettingsWithVeryManyEntries_AreCleanedInLinearTime()
    {
        var small = Installed(SmallGroups);
        var large = Installed(LargeGroups);

        var smallTime = TimeSpan.Zero;
        var largeTime = TimeSpan.Zero;
        for (var run = 0; run < Runs; run++)
        {
            smallTime += await CpuTimeAsync(small.Installed, small.Original, SmallPerLarge) / SmallPerLarge;
            largeTime += await CpuTimeAsync(large.Installed, large.Original, 1);
        }

        smallTime /= Runs;
        largeTime /= Runs;
        Assert.True(largeTime < Budget, $"{LargeGroups} entries took {(long)largeTime.TotalMilliseconds} ms of CPU time");
        Assert.True(
            largeTime < (smallTime * MaxGrowth) + Slack,
            $"{SmallGroups} entries took {(long)smallTime.TotalMilliseconds} ms, {LargeGroups} took {(long)largeTime.TotalMilliseconds} ms of CPU time");
    }

    // The developer's own hooks on every event Tenet uses, with Tenet's entries inserted the way init does.
    private static (string Original, string Installed) Installed(int groups)
    {
        var builder = new StringBuilder("{\n  \"hooks\": {\n");
        var events = ClaudeCodeHookEntry.All.Select(entry => entry.Event).Distinct().ToList();
        for (var index = 0; index < events.Count; index++)
        {
            builder.Append("    \"").Append(events[index]).Append("\": [\n");
            for (var group = 0; group < groups / events.Count; group++)
            {
                builder.Append(group == 0 ? "" : ",\n").Append("      {\"hooks\": [{\"type\": \"command\", \"command\": \"echo ").Append(group).Append("\"}]}");
            }

            builder.Append("\n    ]").Append(index == events.Count - 1 ? "\n" : ",\n");
        }

        var original = builder.Append("  }\n}\n").ToString();
        var installed = ClaudeCodeSettings.Insert(ClaudeCodeSettings.Parse(original).Value, ClaudeCodeHookEntry.All).Value;
        return (original, installed);
    }

    // A full collection first, outside the measured work, so garbage left by earlier work is not charged to it.
    private async Task<TimeSpan> CpuTimeAsync(string installed, string original, int times)
    {
        var path = Path.Combine(root, ".claude", "settings.json");
        var step = new ClaudeCodeHooksRemovalStep(new GuardedFiles(), new GuardedDeletions(), ClaudeCodeHookEntry.All);
        var total = TimeSpan.Zero;
        for (var time = 0; time < times; time++)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, installed, TestContext.Current.CancellationToken);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var before = Environment.CpuUsage.TotalTime;
            await step.RunAsync(new UninstallContext(root, new HashSet<InstalledItem>()), TestContext.Current.CancellationToken);
            total += Environment.CpuUsage.TotalTime - before;
            Assert.Equal(original, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        }

        return total;
    }
}

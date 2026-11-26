using System.Text;
using Tenet.Cli.Init;

namespace Tenet.Cli.Tests.Init;

// .claude/settings.json comes from the repository, so a hostile one must not hang `tenet init` or `tenet doctor`:
// checking a "hooks" object with very many events for Tenet's entries and for foreign `tenet hook` commands grows no
// faster than the file (the T1.16 review found 160,000 events took about 5 minutes). CPU time, measured alone in its
// collection, as in YamlOutlineSizeTests: small and large files in turns over the same volume of text.
[Collection(CpuTimingCollection.Name)]
public sealed class ClaudeCodeSettingsSizeTests
{
    private const int SmallEvents = 25_000;
    private const int LargeEvents = 100_000;
    private const int SmallPerLarge = LargeEvents / SmallEvents;
    private const int Runs = 3;
    private const int MaxGrowth = 8;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(50);

    [Fact]
    public void FR20_HooksObjectWithVeryManyEvents_IsCheckedInLinearTime()
    {
        var small = Settings(SmallEvents);
        var large = Settings(LargeEvents);
        Assert.Equal(10, Check(Settings(10)));

        var smallTime = TimeSpan.Zero;
        var largeTime = TimeSpan.Zero;
        for (var run = 0; run < Runs; run++)
        {
            smallTime += CpuTime(small, SmallPerLarge) / SmallPerLarge;
            largeTime += CpuTime(large, 1);
        }

        smallTime /= Runs;
        largeTime /= Runs;
        Assert.True(largeTime < Budget, $"{LargeEvents} events took {(long)largeTime.TotalMilliseconds} ms of CPU time");
        Assert.True(
            largeTime < (smallTime * MaxGrowth) + Slack,
            $"{SmallEvents} events took {(long)smallTime.TotalMilliseconds} ms, {LargeEvents} events took {(long)largeTime.TotalMilliseconds} ms of CPU time");
    }

    // A full collection first, outside the check, so garbage left by earlier work is not charged to this text.
    private static TimeSpan CpuTime(string text, int times)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = Environment.CpuUsage.TotalTime;
        for (var time = 0; time < times; time++)
        {
            Check(text);
        }

        return Environment.CpuUsage.TotalTime - before;
    }

    // What doctor does with the file: parse, look for each of Tenet's entries, count foreign `tenet hook` commands.
    private static int Check(string text)
    {
        var settings = ClaudeCodeSettings.Parse(text);
        Assert.True(settings.IsSuccess);
        foreach (var entry in ClaudeCodeHookEntry.All)
        {
            ClaudeCodeSettings.Find(settings.Value.Hooks, entry);
        }

        return ClaudeCodeSettings.CountForeignTenetCommands(settings.Value.Hooks, ClaudeCodeHookEntry.All);
    }

    // Every event has one handler running a `tenet hook` command Tenet does not write.
    private static string Settings(int events)
    {
        var builder = new StringBuilder("{\"hooks\":{");
        for (var index = 0; index < events; index++)
        {
            builder.Append(index == 0 ? "" : ",")
                .Append("\"E").Append(index)
                .Append("\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"tenet hook x y\"}]}]");
        }

        return builder.Append("}}").ToString();
    }
}

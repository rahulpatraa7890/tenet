using System.Text;
using Tenet.Cli.Init;

namespace Tenet.Cli.Tests.Init;

// A lefthook or pre-commit config comes from the repository, so a hostile one must not hang `tenet init`: reading a
// mapping with very many keys (and checking them for duplicates) grows no faster than the file. Time is the CPU time
// the process spends, measured alone in its collection, as in RedactorHostileInputTests: small and large files are
// read in turns over the same volume of text (four small against one large).
[Collection(CpuTimingCollection.Name)]
public sealed class YamlOutlineSizeTests
{
    private const int SmallKeys = 25_000;
    private const int LargeKeys = 100_000;
    private const int SmallPerLarge = LargeKeys / SmallKeys;
    private const int Runs = 3;
    private const int MaxGrowth = 8;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(50);

    [Fact]
    public void FR16_MappingWithVeryManyKeys_IsReadInLinearTime()
    {
        var small = Keys(SmallKeys);
        var large = Keys(LargeKeys);
        Assert.True(YamlOutline.Parse(Keys(10), "lefthook.yml").IsSuccess);

        var smallTime = TimeSpan.Zero;
        var largeTime = TimeSpan.Zero;
        for (var run = 0; run < Runs; run++)
        {
            smallTime += CpuTime(small, SmallPerLarge) / SmallPerLarge;
            largeTime += CpuTime(large, 1);
        }

        smallTime /= Runs;
        largeTime /= Runs;
        Assert.True(largeTime < Budget, $"{LargeKeys} keys took {(long)largeTime.TotalMilliseconds} ms of CPU time");
        Assert.True(
            largeTime < (smallTime * MaxGrowth) + Slack,
            $"{SmallKeys} keys took {(long)smallTime.TotalMilliseconds} ms, {LargeKeys} keys took {(long)largeTime.TotalMilliseconds} ms of CPU time");
    }

    // A full collection first, outside the reading, so garbage left by earlier work is not charged to this text.
    private static TimeSpan CpuTime(string text, int times)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = Environment.CpuUsage.TotalTime;
        for (var time = 0; time < times; time++)
        {
            Assert.True(YamlOutline.Parse(text, "lefthook.yml").IsSuccess);
        }

        return Environment.CpuUsage.TotalTime - before;
    }

    private static string Keys(int count)
    {
        var builder = new StringBuilder();
        for (var key = 0; key < count; key++)
        {
            builder.Append('k').Append(key).Append(": 1\n");
        }

        return builder.ToString();
    }
}

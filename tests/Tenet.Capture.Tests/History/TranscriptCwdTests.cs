using System.Text;
using Tenet.Capture.History;

namespace Tenet.Capture.Tests.History;

// Finding a transcript's cwd (SPEC.md §7.18, owner decision P2-12a): the lines from the start up to the first one whose
// JSON object has a string cwd, at most 64 lines and 1 MiB (R-SEC-16: each limit is tested with input just over it).
public sealed class TranscriptCwdTests : IDisposable
{
    private const string Bookkeeping = "{\"type\":\"mode\",\"mode\":\"normal\"}\n";

    private readonly string folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet-tests-cwd-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static string Cwd(string cwd) => "{\"type\":\"user\",\"cwd\":" + "\"" + System.Text.Json.JsonEncodedText.Encode(cwd) + "\"" + "}\n";

    [Fact]
    public void FR23_TheFirstLineWithACwd_GivesIt()
    {
        var path = Write(Bookkeeping + Bookkeeping + Bookkeeping + Cwd("/work/a") + Cwd("/work/b"));

        Assert.Equal("/work/a", TranscriptCwd.Find(path)?.Cwd);
    }

    [Theory]
    [InlineData(63, "/work/a")]
    [InlineData(64, null)]
    public void FR23_ACwdIsLookedForInTheFirst64LinesOnly(int linesBefore, string? expected)
    {
        var path = Write(string.Concat(Enumerable.Repeat(Bookkeeping, linesBefore)) + Cwd("/work/a"));

        Assert.Equal(expected, TranscriptCwd.Find(path)?.Cwd);
    }

    // The 1 MiB limit is on the bytes read: a cwd line that ends exactly at it is read; one byte more and it is not.
    [Theory]
    [InlineData(0, "/work/a")]
    [InlineData(1, null)]
    public void FR23_ACwdIsLookedForInTheFirstMebibyteOnly(int bytesOver, string? expected)
    {
        var line = Cwd("/work/a");
        var padding = TranscriptCwd.MaxBytes - Encoding.UTF8.GetByteCount(line) + bytesOver;
        var first = "{\"type\":\"pad\",\"p\":\"" + new string('x', padding - 22) + "\"}\n";
        Assert.Equal(padding, Encoding.UTF8.GetByteCount(first));

        Assert.Equal(expected, TranscriptCwd.Find(Write(first + line))?.Cwd);
    }

    // Only a top-level string cwd counts; malformed lines and nested or non-string cwd values are passed over.
    [Fact]
    public void FR23_OnlyATopLevelStringCwdCounts()
    {
        var path = Write(
            "not json\n"
            + "{\"message\":{\"cwd\":\"/nested\"}}\n"
            + "{\"cwd\":42}\n"
            + "[\"cwd\",\"/array\"]\n"
            + Cwd("/work/a"));

        Assert.Equal("/work/a", TranscriptCwd.Find(path)?.Cwd);
    }

    // SPEC.md §7.1: a half-written last line is not consumed.
    [Fact]
    public void FR23_AHalfWrittenLastLine_IsNotRead()
    {
        var path = Write(Bookkeeping + Cwd("/work/a").TrimEnd('\n'));

        Assert.Null(TranscriptCwd.Find(path)?.Cwd);
    }

    [Fact]
    public void FR23_AByteOrderMarkAtTheStart_IsSkipped()
    {
        var path = Path.Combine(folder, "bom.jsonl");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Cwd("/work/a"))]);

        Assert.Equal("/work/a", TranscriptCwd.Find(path)?.Cwd);
    }

    [Fact]
    public void FR23_AMissingOrEmptyTranscript_HasNoCwd()
    {
        Assert.Null(TranscriptCwd.Find(Path.Combine(folder, "missing.jsonl"))?.Cwd);
        Assert.Null(TranscriptCwd.Find(Write(""))?.Cwd);
    }

    // P2-12b: the session starts at the transcript's first timestamp: the first top-level string timestamp among the
    // lines read for the cwd, up to and including the cwd line, parsed as the parser parses event times (UTC assumed).
    [Fact]
    public void FR23_TheFirstTimestampOfTheLinesRead_IsTheStart()
    {
        var path = Write(
            Bookkeeping
            + "{\"type\":\"queue-operation\",\"timestamp\":\"not a time\"}\n"
            + "{\"type\":\"queue-operation\",\"message\":{\"timestamp\":\"2026-11-01T00:00:00Z\"}}\n"
            + "{\"type\":\"queue-operation\",\"timestamp\":\"2026-11-20T08:59:00.500\"}\n"
            + "{\"type\":\"user\",\"timestamp\":\"2026-11-20T09:00:00.000Z\",\"cwd\":\"/work/a\"}\n");

        var start = TranscriptCwd.Find(path);

        Assert.Equal(new DateTimeOffset(2026, 11, 20, 8, 59, 0, 500, TimeSpan.Zero), start?.FirstTimestamp);
        Assert.Equal(TimeSpan.Zero, start?.FirstTimestamp?.Offset);
    }

    // A timestamp after the cwd line is never read.
    [Fact]
    public void FR23_WithNoTimestampUpToTheCwdLine_ThereIsNoStart()
    {
        var path = Write(Bookkeeping + Cwd("/work/a") + "{\"type\":\"user\",\"timestamp\":\"2026-11-20T09:00:00Z\"}\n");

        var start = TranscriptCwd.Find(path);

        Assert.Equal("/work/a", start?.Cwd);
        Assert.Null(start?.FirstTimestamp);
    }

    private string Write(string text)
    {
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }
}


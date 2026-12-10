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

        Assert.Equal("/work/a", TranscriptCwd.Find(path));
    }

    [Theory]
    [InlineData(63, "/work/a")]
    [InlineData(64, null)]
    public void FR23_ACwdIsLookedForInTheFirst64LinesOnly(int linesBefore, string? expected)
    {
        var path = Write(string.Concat(Enumerable.Repeat(Bookkeeping, linesBefore)) + Cwd("/work/a"));

        Assert.Equal(expected, TranscriptCwd.Find(path));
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

        Assert.Equal(expected, TranscriptCwd.Find(Write(first + line)));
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

        Assert.Equal("/work/a", TranscriptCwd.Find(path));
    }

    // SPEC.md §7.1: a half-written last line is not consumed.
    [Fact]
    public void FR23_AHalfWrittenLastLine_IsNotRead()
    {
        var path = Write(Bookkeeping + Cwd("/work/a").TrimEnd('\n'));

        Assert.Null(TranscriptCwd.Find(path));
    }

    [Fact]
    public void FR23_AByteOrderMarkAtTheStart_IsSkipped()
    {
        var path = Path.Combine(folder, "bom.jsonl");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Cwd("/work/a"))]);

        Assert.Equal("/work/a", TranscriptCwd.Find(path));
    }

    [Fact]
    public void FR23_AMissingOrEmptyTranscript_HasNoCwd()
    {
        Assert.Null(TranscriptCwd.Find(Path.Combine(folder, "missing.jsonl")));
        Assert.Null(TranscriptCwd.Find(Write("")));
    }

    private string Write(string text)
    {
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }
}


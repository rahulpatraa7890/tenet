using System.Text;
using Tenet.Capture.Lines;

namespace Tenet.Capture.Tests.Lines;

/// <summary>The line reader's limits: the maximum line length and the byte order mark (review of T1.7).</summary>
public sealed class CompleteLineReaderTests
{
    private const int Cap = 10;

    // Two lines over the cap between short ones: 15 and 25 bytes, longer than the reader's first buffer (Cap + 1).
    private static readonly string Text = "aa\n" + new string('b', 15) + "\n" + "cc\n" + new string('d', 25) + "\n" + "ee\n";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LineLongerThanTheCap_IsReportedTooLong_AndReadingGoesOnAfterIt()
    {
        var lines = await ReadAsync(Encoding.UTF8.GetBytes(Text), 0);

        Assert.Equal(
            [
                new Line(0, "aa", 3),
                new Line(3, null, 19),
                new Line(19, "cc", 22),
                new Line(22, null, 48),
                new Line(48, "ee", 51),
            ],
            lines);
    }

    [Fact]
    public async Task LineOfExactlyTheCap_IsRead()
    {
        var line = new string('x', Cap);

        var lines = await ReadAsync(Encoding.UTF8.GetBytes(line + "\n"), 0);

        Assert.Equal([new Line(0, line, Cap + 1)], lines);
    }

    // A long line without its \n is still being written: nothing is reported until it is complete.
    [Fact]
    public async Task LineLongerThanTheCap_WithoutItsLineEnding_Waits()
    {
        var lines = await ReadAsync(Encoding.UTF8.GetBytes("aa\n" + new string('b', 40)), 0);

        Assert.Equal([new Line(0, "aa", 3)], lines);
    }

    [Fact]
    public async Task ChunkedReads_AtEveryCutPoint_EqualOneFullRead()
    {
        var bytes = Encoding.UTF8.GetBytes(Text);
        var full = await ReadAsync(bytes, 0);

        for (var cut = 0; cut <= bytes.Length; cut++)
        {
            var first = await ReadAsync(bytes[..cut], 0);
            var second = await ReadAsync(bytes, first.Count == 0 ? 0 : first[^1].NextOffset);

            Assert.Equal(full, [.. first, .. second]);
        }
    }

    [Fact]
    public async Task ByteOrderMark_AtOffsetZero_IsNotPartOfTheFirstLine()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. "aa\ncc\n"u8];

        var lines = await ReadAsync(bytes, 0);

        Assert.Equal([new Line(0, "aa", 6), new Line(6, "cc", 9)], lines);
    }

    [Fact]
    public async Task OffsetBeyondTheEnd_ReadsNothing()
    {
        Assert.Empty(await ReadAsync("aa\n"u8.ToArray(), long.MaxValue));
    }

    private static async Task<List<Line>> ReadAsync(byte[] bytes, long offset)
    {
        await using var stream = new MemoryStream(bytes, writable: false);
        var lines = new List<Line>();
        await foreach (var line in CompleteLineReader.ReadAsync(stream, offset, Cap, Token))
        {
            lines.Add(new Line(line.Offset, line.IsTooLong ? null : Encoding.UTF8.GetString(line.Bytes.Span), line.NextOffset));
        }

        return lines;
    }

    /// <summary>A line as read: its text, or null when it was too long.</summary>
    private sealed record Line(long Offset, string? Text, long NextOffset);
}

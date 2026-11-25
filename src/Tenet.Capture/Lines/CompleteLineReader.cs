using System.Runtime.CompilerServices;

namespace Tenet.Capture.Lines;

/// <summary>
/// Reads the complete lines of a seekable stream from a byte offset (SPEC.md §7.1 step 4). A line is complete when its
/// <c>\n</c> has been written. Bytes after the last <c>\n</c> are a half-written line and are left for the next read.
/// A <c>\r</c> before the <c>\n</c> stays in the line; to a JSON reader it is whitespace. A UTF-8 byte order mark at
/// offset 0 is not part of the first line. A line longer than the maximum is reported as too long, without its bytes,
/// once its <c>\n</c> has been written, so memory stays bounded.
/// </summary>
internal static class CompleteLineReader
{
    private const int InitialBufferSize = 64 * 1024;
    private const byte NewLine = (byte)'\n';
    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    public static async IAsyncEnumerable<TranscriptLine> ReadAsync(
        Stream stream,
        long offset,
        int maxLineBytes,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);
        if (offset >= stream.Length)
        {
            yield break;
        }

        stream.Seek(offset, SeekOrigin.Begin);

        var buffer = new byte[Math.Min(InitialBufferSize, maxLineBytes + 1)];
        var bufferOffset = offset;
        var filled = 0;
        var lineStart = 0;
        long? tooLongLineStart = null;

        while (true)
        {
            if (filled == buffer.Length)
            {
                var kept = filled - lineStart;
                if (kept > maxLineBytes)
                {
                    // The unfinished line is already too long: drop its bytes and look only for its end.
                    tooLongLineStart ??= bufferOffset + lineStart;
                    bufferOffset += filled;
                    filled = 0;
                    lineStart = 0;
                }
                else
                {
                    // Keep only the unfinished line; grow, up to one byte over the maximum, when it fills the buffer.
                    var target = kept == buffer.Length
                        ? new byte[(int)Math.Min(buffer.Length * 2L, maxLineBytes + 1L)]
                        : buffer;
                    Buffer.BlockCopy(buffer, lineStart, target, 0, kept);
                    buffer = target;
                    bufferOffset += lineStart;
                    filled = kept;
                    lineStart = 0;
                }
            }

            var read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                yield break;
            }

            var scanFrom = filled;
            filled += read;
            int newLine;
            while ((newLine = Array.IndexOf(buffer, NewLine, scanFrom, filled - scanFrom)) >= 0)
            {
                var start = tooLongLineStart ?? bufferOffset + lineStart;
                var next = bufferOffset + newLine + 1;
                // The buffer never holds more than maxLineBytes + 1 bytes, so a complete line in it is never too long.
                yield return tooLongLineStart is not null
                    ? new TranscriptLine(start, ReadOnlyMemory<byte>.Empty, next, IsTooLong: true)
                    : new TranscriptLine(start, WithoutByteOrderMark(buffer.AsMemory(lineStart, newLine - lineStart), start), next);
                tooLongLineStart = null;
                lineStart = newLine + 1;
                scanFrom = lineStart;
            }
        }
    }

    private static ReadOnlyMemory<byte> WithoutByteOrderMark(ReadOnlyMemory<byte> line, long lineOffset) =>
        lineOffset == 0 && line.Span.StartsWith(ByteOrderMark) ? line[ByteOrderMark.Length..] : line;
}

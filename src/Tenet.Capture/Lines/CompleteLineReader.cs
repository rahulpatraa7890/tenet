using System.Runtime.CompilerServices;

namespace Tenet.Capture.Lines;

/// <summary>
/// Reads the complete lines of a seekable stream from a byte offset (SPEC.md §7.1 step 4). A line is complete when its
/// <c>\n</c> has been written. Bytes after the last <c>\n</c> are a half-written line and are left for the next read.
/// A <c>\r</c> before the <c>\n</c> stays in the line; to a JSON reader it is whitespace.
/// </summary>
internal static class CompleteLineReader
{
    private const int InitialBufferSize = 64 * 1024;
    private const byte NewLine = (byte)'\n';

    public static async IAsyncEnumerable<TranscriptLine> ReadAsync(
        Stream stream,
        long offset,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        stream.Seek(offset, SeekOrigin.Begin);

        var buffer = new byte[InitialBufferSize];
        var bufferOffset = offset;
        var filled = 0;
        var lineStart = 0;

        while (true)
        {
            if (filled == buffer.Length)
            {
                // Keep only the unfinished line; grow when that line alone fills the buffer.
                var kept = filled - lineStart;
                var target = kept == buffer.Length ? new byte[buffer.Length * 2] : buffer;
                Buffer.BlockCopy(buffer, lineStart, target, 0, kept);
                buffer = target;
                bufferOffset += lineStart;
                filled = kept;
                lineStart = 0;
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
                yield return new TranscriptLine(
                    bufferOffset + lineStart,
                    buffer.AsMemory(lineStart, newLine - lineStart),
                    bufferOffset + newLine + 1);
                lineStart = newLine + 1;
                scanFrom = lineStart;
            }
        }
    }
}

using System.Buffers;
using System.Text.Json;
using Tenet.Capture.Ingest;

namespace Tenet.Capture.History;

/// <summary>
/// The working folder a Claude Code transcript was recorded in (SPEC.md §7.18, owner decision P2-12a). A real transcript
/// starts with bookkeeping lines that carry no <c>cwd</c>, so the lines are read from the start up to the first one whose
/// JSON object has a string <c>cwd</c>, at most <see cref="MaxLines"/> complete lines within the first
/// <see cref="MaxBytes"/> bytes (R-SEC-16). The transcript is opened read-only (R-SEC-5) and never when it reports a
/// length of 0 (SPEC.md §7.1 step 3).
/// </summary>
internal static class TranscriptCwd
{
    /// <summary>The most lines read to find the cwd.</summary>
    public const int MaxLines = 64;

    /// <summary>The most bytes read to find the cwd: 1 MiB.</summary>
    public const int MaxBytes = 1024 * 1024;

    private static readonly byte[] ByteOrderMark = [0xEF, 0xBB, 0xBF];

    /// <summary>The cwd recorded in the transcript at <paramref name="path"/>, or null when none is found within the limits.</summary>
    public static string? Find(string path)
    {
        if (TranscriptFile.ReportsNoContent(path) || TranscriptFile.OpenReadOnly(path) is not { } transcript)
        {
            return null;
        }

        var buffer = ArrayPool<byte>.Shared.Rent(MaxBytes);
        try
        {
            using (transcript)
            {
                // A stream that cannot seek is not a regular file (SPEC.md §7.1 step 3).
                return transcript.CanSeek ? FirstCwd(buffer.AsSpan(0, ReadAtMost(transcript, buffer.AsSpan(0, MaxBytes)))) : null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // Reads until the buffer is full or the file ends: the limit is enforced while reading, whatever length is reported.
    private static int ReadAtMost(Stream transcript, Span<byte> buffer)
    {
        var total = 0;
        int read;
        while (total < buffer.Length && (read = transcript.Read(buffer[total..])) > 0)
        {
            total += read;
        }

        return total;
    }

    // Only complete lines count: a half-written last line is not read (SPEC.md §7.1 step 4).
    private static string? FirstCwd(ReadOnlySpan<byte> text)
    {
        if (text.StartsWith(ByteOrderMark))
        {
            text = text[ByteOrderMark.Length..];
        }

        for (var line = 0; line < MaxLines; line++)
        {
            var end = text.IndexOf((byte)'\n');
            if (end < 0)
            {
                return null;
            }

            if (Cwd(text[..end]) is { } cwd)
            {
                return cwd;
            }

            text = text[(end + 1)..];
        }

        return null;
    }

    // The value of the top-level string property "cwd" of a JSON object line; a malformed line has none.
    private static string? Cwd(ReadOnlySpan<byte> line)
    {
        try
        {
            var reader = new Utf8JsonReader(line);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isCwd = reader.ValueTextEquals("cwd"u8);
                reader.Read();
                if (isCwd && reader.TokenType == JsonTokenType.String)
                {
                    return reader.GetString();
                }

                reader.Skip();
            }

            return null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

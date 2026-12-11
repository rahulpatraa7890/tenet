namespace Tenet.Agent.Llm;

/// <summary>Reads a stream up to a limit, enforced while reading; a reported length is never trusted (R-SEC-16).</summary>
internal static class BoundedRead
{
    /// <summary>
    /// The stream's bytes, or null when it holds more than <paramref name="limit"/> bytes: at most one byte past the
    /// limit is ever read.
    /// </summary>
    public static async Task<byte[]?> ReadAsync(Stream stream, int limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[Math.Min(limit + 1, 81920)];
        using var memory = new MemoryStream();
        while (memory.Length <= limit)
        {
            var wanted = (int)Math.Min(buffer.Length, limit + 1 - memory.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return memory.ToArray();
            }

            memory.Write(buffer, 0, read);
        }

        return null;
    }
}

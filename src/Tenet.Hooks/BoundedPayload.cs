namespace Tenet.Hooks;

/// <summary>Reads a hook payload from stdin with a size cap (SPEC.md §3.3); a larger payload is never read in full.</summary>
internal static class BoundedPayload
{
    private const int ChunkBytes = 64 * 1024;

    /// <summary>All bytes of <paramref name="stream"/>, or null as soon as it holds more than <paramref name="maxBytes"/>.</summary>
    public static async Task<ReadOnlyMemory<byte>?> ReadAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[ChunkBytes];
        while (true)
        {
            // Ask for at most one byte past the cap, so an oversized payload is noticed without reading on.
            var wanted = (int)Math.Min(chunk.Length, maxBytes - buffer.Length + 1);
            var read = await stream.ReadAsync(chunk.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length);
            }

            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }
    }
}

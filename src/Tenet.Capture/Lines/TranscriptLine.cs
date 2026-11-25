namespace Tenet.Capture.Lines;

/// <summary>
/// One complete transcript line without its <c>\n</c>: where it starts, its bytes, and the offset just after its
/// <c>\n</c>. A line over the maximum length has <see cref="IsTooLong"/> set and no bytes. <see cref="Bytes"/> is
/// valid only until the reader moves to the next line.
/// </summary>
internal readonly record struct TranscriptLine(long Offset, ReadOnlyMemory<byte> Bytes, long NextOffset, bool IsTooLong = false);

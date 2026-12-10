using Tenet.Capture.Lines;
using Tenet.Core.Capture;
using Tenet.Core.Domain;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// Reads Claude Code's JSONL transcript into events (SPEC.md §3.2, §7.1; R-PAT-1). Only complete lines are read; a
/// line that cannot be used is skipped with a warning and never stops the parse (FR-3, R-ERR-2). It parses only: it
/// does not redact or store (R-SOLID-S).
/// </summary>
public sealed class ClaudeCodeTranscriptParser : ITranscriptParser
{
    /// <summary>The longest line read (64 MiB); a longer line is skipped with a warning (SPEC.md §7.1 step 4).</summary>
    public const int MaxLineBytes = 64 * 1024 * 1024;

    /// <summary>
    /// The most one call reads (64 MiB, SPEC.md §7.1 step 4): it stops after the complete line that reaches it, and the
    /// next call goes on from there.
    /// </summary>
    public const long MaxBytesPerCall = 64 * 1024 * 1024;

    private readonly int maxLineBytes;
    private readonly long maxBytesPerCall;

    /// <summary>Creates a parser with the limits of SPEC.md §7.1 step 4.</summary>
    public ClaudeCodeTranscriptParser()
        : this(MaxLineBytes, MaxBytesPerCall)
    {
    }

    internal ClaudeCodeTranscriptParser(int maxLineBytes, long maxBytesPerCall = MaxBytesPerCall)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytesPerCall);
        this.maxLineBytes = maxLineBytes;
        this.maxBytesPerCall = maxBytesPerCall;
    }

    /// <inheritdoc />
    public AiTool Tool => AiTool.ClaudeCode;

    /// <inheritdoc />
    public async Task<TranscriptParseResult> ParseAsync(Stream transcript, long offset, CancellationToken cancellationToken)
    {
        var lines = new List<TranscriptLineEvents>();
        var warnings = new List<TranscriptWarning>();
        var nextOffset = offset;
        string? newestMainThreadModel = null;

        await foreach (var line in CompleteLineReader.ReadAsync(transcript, offset, maxLineBytes, cancellationToken).ConfigureAwait(false))
        {
            nextOffset = line.NextOffset;
            if (line.IsTooLong)
            {
                warnings.Add(new TranscriptWarning(line.Offset, TranscriptWarningReason.MalformedLine));
            }
            else if (!IsBlank(line.Bytes.Span))
            {
                var mapped = ClaudeCodeLineMapper.Map(line.Bytes);
                if (mapped.Events.Count > 0)
                {
                    lines.Add(new TranscriptLineEvents(line.Offset, mapped.Events));
                }

                newestMainThreadModel = mapped.MainThreadModel ?? newestMainThreadModel;
                if (mapped.SkipReason is { } reason)
                {
                    warnings.Add(new TranscriptWarning(line.Offset, reason));
                }
            }

            if (nextOffset - offset >= maxBytesPerCall)
            {
                return new TranscriptParseResult(lines, warnings, nextOffset, newestMainThreadModel) { ReachedLimit = true };
            }
        }

        return new TranscriptParseResult(lines, warnings, nextOffset, newestMainThreadModel);
    }

    private static bool IsBlank(ReadOnlySpan<byte> line) => line.Trim(" \t\r"u8).IsEmpty;
}

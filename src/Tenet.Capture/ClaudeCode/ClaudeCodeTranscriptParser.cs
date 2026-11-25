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
    /// <inheritdoc />
    public AiTool Tool => AiTool.ClaudeCode;

    /// <inheritdoc />
    public async Task<TranscriptParseResult> ParseAsync(Stream transcript, long offset, CancellationToken cancellationToken)
    {
        var events = new List<TranscriptEvent>();
        var warnings = new List<TranscriptWarning>();
        var nextOffset = offset;

        await foreach (var line in CompleteLineReader.ReadAsync(transcript, offset, cancellationToken).ConfigureAwait(false))
        {
            nextOffset = line.NextOffset;
            if (IsBlank(line.Bytes.Span))
            {
                continue;
            }

            var mapped = ClaudeCodeLineMapper.Map(line.Bytes);
            events.AddRange(mapped.Events);
            if (mapped.SkipReason is { } reason)
            {
                warnings.Add(new TranscriptWarning(line.Offset, reason));
            }
        }

        return new TranscriptParseResult(events, warnings, nextOffset);
    }

    private static bool IsBlank(ReadOnlySpan<byte> line) => line.Trim(" \t\r"u8).IsEmpty;
}

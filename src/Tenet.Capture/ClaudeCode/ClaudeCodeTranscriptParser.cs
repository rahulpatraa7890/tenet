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
    /// <summary>The longest line read (64 MiB); a longer line is skipped with a warning.</summary>
    public const int MaxLineBytes = 64 * 1024 * 1024;

    private readonly int maxLineBytes;

    /// <summary>Creates a parser that reads lines of up to <see cref="MaxLineBytes"/>.</summary>
    public ClaudeCodeTranscriptParser()
        : this(MaxLineBytes)
    {
    }

    internal ClaudeCodeTranscriptParser(int maxLineBytes) => this.maxLineBytes = maxLineBytes;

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
                continue;
            }

            if (IsBlank(line.Bytes.Span))
            {
                continue;
            }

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

        return new TranscriptParseResult(lines, warnings, nextOffset, newestMainThreadModel);
    }

    private static bool IsBlank(ReadOnlySpan<byte> line) => line.Trim(" \t\r"u8).IsEmpty;
}

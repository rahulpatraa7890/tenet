using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>Reads one AI tool's transcript format into events, starting at a byte offset (SPEC.md §6, §7.1; R-PAT-1).</summary>
public interface ITranscriptParser
{
    /// <summary>The AI tool whose transcript format this parser reads.</summary>
    AiTool Tool { get; }

    /// <summary>
    /// Parses the complete lines of a seekable <paramref name="transcript"/> from <paramref name="offset"/> to its end, or
    /// until the per-call limit of SPEC.md §7.1 step 4 is reached (<see cref="TranscriptParseResult.ReachedLimit"/>). A
    /// half-written last line is left for the next call; a line that cannot be used is skipped with a warning.
    /// </summary>
    Task<TranscriptParseResult> ParseAsync(Stream transcript, long offset, CancellationToken cancellationToken);
}

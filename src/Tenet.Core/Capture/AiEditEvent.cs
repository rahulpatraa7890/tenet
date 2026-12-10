using Tenet.Core.Domain;

namespace Tenet.Core.Capture;

/// <summary>
/// An AI edit: a tool call that wrote <paramref name="WrittenText"/> into <paramref name="FilePath"/> (FR-2).
/// <paramref name="ReplacedText"/> is the text the edit replaced, or null when the whole file was written.
/// <paramref name="ReplaceAll"/> is true when every occurrence of the replaced text was replaced (Claude Code's
/// <c>Edit</c> flag <c>replace_all</c>; DECISIONS P2-2c); a whole-file write has it false.
/// </summary>
public sealed record AiEditEvent(
    DateTimeOffset Timestamp,
    string Model,
    string ToolName,
    string FilePath,
    string? ReplacedText,
    string WrittenText,
    bool ReplaceAll = false) : TranscriptEvent(Timestamp)
{
    /// <inheritdoc />
    public override EventKind Kind => EventKind.Edit;
}

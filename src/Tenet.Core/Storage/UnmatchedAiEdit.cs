using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>
/// An AI edit not yet matched to a commit, with what its edit event recorded (SPEC.md §7.2 "AI edits"; DECISIONS
/// P2-2a): <paramref name="ReplacedText"/> is the redacted text the edit replaced, null for a whole-file write, and
/// <paramref name="ReplaceAll"/> is the edit's <c>replace_all</c>, false when the event has no such field.
/// </summary>
public sealed record UnmatchedAiEdit(AiEdit AiEdit, string? ReplacedText, bool ReplaceAll);

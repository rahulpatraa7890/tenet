using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>
/// An AI edit of a session with what its edit event recorded (SPEC.md §7.3 "after"; DECISIONS P2-2a, P2-30):
/// <paramref name="ReplacedText"/> is the redacted text the edit replaced, null for a whole-file write, and
/// <paramref name="ReplaceAll"/> is the edit's <c>replace_all</c>, false when the event has no such field.
/// </summary>
public sealed record SessionAiEdit(AiEdit AiEdit, string? ReplacedText, bool ReplaceAll);

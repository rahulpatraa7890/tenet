using Tenet.Core.Domain;

namespace Tenet.Agent.Corrections;

/// <summary>
/// One edited region of a file in a session (SPEC.md §7.2): the AI's final text of it, with LF line endings, and the
/// chain of AI edits that made it, in transcript order.
/// </summary>
internal sealed record EditedRegion(string File, string FinalText, IReadOnlyList<AiEdit> Chain);

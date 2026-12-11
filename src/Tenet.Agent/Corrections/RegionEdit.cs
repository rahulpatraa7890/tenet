using Tenet.Core.Domain;

namespace Tenet.Agent.Corrections;

/// <summary>
/// One AI edit as the region model reads it (SPEC.md §7.2): the stored <paramref name="AiEdit"/>, whose
/// <c>AfterText</c> is the written text, <paramref name="ReplacedText"/>, the redacted text the edit replaced (the edit
/// event's <c>replaced</c>), or null for a whole-file <c>Write</c>, and <paramref name="ReplaceAll"/>, the edit event's
/// <c>replace_all</c>: true when every occurrence of the replaced text was replaced (DECISIONS P2-2c).
/// </summary>
internal sealed record RegionEdit(AiEdit AiEdit, string? ReplacedText, bool ReplaceAll);

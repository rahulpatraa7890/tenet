using Tenet.Core.Domain;

namespace Tenet.Agent.Corrections;

/// <summary>
/// One AI edit as the region model reads it (SPEC.md §7.2): the stored <paramref name="AiEdit"/>, whose
/// <c>AfterText</c> is the written text, and <paramref name="ReplacedText"/>, the redacted text the edit replaced
/// (the edit event's <c>replaced</c>), or null for a whole-file <c>Write</c>.
/// </summary>
internal sealed record RegionEdit(AiEdit AiEdit, string? ReplacedText);

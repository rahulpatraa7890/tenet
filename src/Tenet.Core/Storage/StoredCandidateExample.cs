using System.Text.Json.Serialization;

namespace Tenet.Core.Storage;

/// <summary>One element of <c>rule_candidates.examples_json</c> (DECISIONS P3-4 e), written with source-generated JSON (R-AOT-3).</summary>
internal sealed record StoredCandidateExample(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("source")] string Source);

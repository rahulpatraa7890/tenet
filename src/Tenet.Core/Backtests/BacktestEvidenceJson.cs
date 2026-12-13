using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tenet.Core.Redaction;

namespace Tenet.Core.Backtests;

/// <summary>
/// The evidence JSON stored in <c>rule_candidates.backtest_json</c> (SPEC.md §7.6; DECISIONS P3-6 (j)): version 1,
/// snake_case names, every string redacted (R-SEC-1), at most <see cref="MaxBytes"/> (R-SEC-16). When it is larger,
/// current hits are dropped from the end, then past catches, and that list is marked truncated; the counts stay exact.
/// </summary>
public static class BacktestEvidenceJson
{
    /// <summary>The most UTF-8 bytes of the stored JSON.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>
    /// The redacted JSON of <paramref name="evidence"/>, cut to fit <see cref="MaxBytes"/>. The cutting stops when both lists
    /// are empty, so it always ends; the JSON of empty lists holds no repository text and is far below the limit.
    /// </summary>
    public static Redacted<string> Serialize(BacktestEvidence evidence, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(redactor);
        var json = Redact(evidence, redactor);
        while (Encoding.UTF8.GetByteCount(json.Value) > MaxBytes && (evidence.CurrentHits.Count > 0 || evidence.PastCatches.Count > 0))
        {
            evidence = evidence.CurrentHits.Count > 0
                ? evidence with { CurrentHits = [.. evidence.CurrentHits.Take(evidence.CurrentHits.Count / 2)], CurrentHitsTruncated = true }
                : evidence with { PastCatches = [.. evidence.PastCatches.Take(evidence.PastCatches.Count / 2)], PastCatchesTruncated = true };
            json = Redact(evidence, redactor);
        }

        return json;
    }

    private static Redacted<string> Redact(BacktestEvidence evidence, IRedactor redactor) =>
        RedactedJson.RedactEachString(redactor, JsonSerializer.Serialize(evidence, BacktestEvidenceJsonContext.Default.BacktestEvidence));
}

/// <summary>The source-generated JSON contract of <see cref="BacktestEvidence"/> (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(BacktestEvidence))]
internal sealed partial class BacktestEvidenceJsonContext : JsonSerializerContext;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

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

    /// <summary>
    /// The evidence in <paramref name="json"/>, as stored in <c>backtest_json</c>; ConfigInvalid when it is not version-1
    /// evidence (SPEC.md §7.7; DECISIONS P3-9 (a)).
    /// </summary>
    public static Result<BacktestEvidence> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var number)
                || number != 1)
            {
                return NotEvidence();
            }

            return root.Deserialize(BacktestEvidenceReadContext.Default.BacktestEvidence) is { } evidence && IsWhole(evidence)
                ? Result<BacktestEvidence>.Success(evidence)
                : NotEvidence();
        }
        catch (JsonException)
        {
            return NotEvidence();
        }
    }

    // Every list and string is there, and the counts are those a rule file can hold (SPEC.md §5.3).
    private static bool IsWhole(BacktestEvidence evidence) =>
        evidence.PastCatchCount is >= 0 and <= BacktestEvidence.MaxCount
        && evidence.CurrentHitCount is >= 0 and <= BacktestEvidence.MaxCount
        && evidence.PastCatches is not null
        && evidence.CurrentHits is not null
        && evidence.PastCatches.All(caught => caught is { Commit: not null, FixedBy: not null, File: not null })
        && evidence.CurrentHits.All(hit => hit is { File: not null } && (hit.Label is null || hit.Label.Reason is not null));

    private static Result<BacktestEvidence> NotEvidence() => Result<BacktestEvidence>.Failure(new Error(
        ErrorCode.ConfigInvalid, "The candidate's backtest evidence is not version-1 backtest evidence (SPEC.md §7.6)."));

    private static Redacted<string> Redact(BacktestEvidence evidence, IRedactor redactor) =>
        RedactedJson.RedactEachString(redactor, JsonSerializer.Serialize(evidence, BacktestEvidenceJsonContext.Default.BacktestEvidence));
}

/// <summary>The source-generated JSON contract of <see cref="BacktestEvidence"/> (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(BacktestEvidence))]
internal sealed partial class BacktestEvidenceJsonContext : JsonSerializerContext;

/// <summary>
/// The contract used to read stored evidence back (SPEC.md §7.7): every constructor parameter is required and a null
/// where none is allowed is refused, so text that is not whole evidence is not read as zeros.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(BacktestEvidence))]
internal sealed partial class BacktestEvidenceReadContext : JsonSerializerContext;

using System.Text.Json;
using System.Text.Json.Serialization;
using Tenet.Core.Profiles;

namespace Tenet.Cli.Profiles;

/// <summary>
/// The JSON of <c>tenet profiles --scorecard --format json</c>, version 1 (SPEC.md §7.21 Details; DECISIONS W4-f T5.6-1;
/// public contract, R-VER-2): the numbers of the text and a <c>comparisons</c> list; without data the lists are empty.
/// </summary>
internal sealed record ScorecardReportJson(
    int Version,
    int WindowDays,
    IReadOnlyList<ScorecardRowJson> Models,
    IReadOnlyList<ScorecardRuleJson> Rules,
    IReadOnlyList<ScorecardComparisonJson> Comparisons)
{
    private const int CurrentVersion = 1;

    /// <summary>Version 1 of <paramref name="scorecard"/> as text.</summary>
    public static string Serialize(Scorecard scorecard)
    {
        ArgumentNullException.ThrowIfNull(scorecard);
        var report = new ScorecardReportJson(
            CurrentVersion,
            scorecard.WindowDays,
            [.. scorecard.Models.Select(ScorecardRowJson.From)],
            [.. scorecard.Rules.Select(rule => new ScorecardRuleJson(rule.RuleId, [.. rule.Models.Select(ScorecardRowJson.From)]))],
            [.. scorecard.Comparisons.Select(ScorecardComparisonJson.From)]);
        return JsonSerializer.Serialize(report, ScorecardJsonContext.Default.ScorecardReportJson);
    }
}

/// <summary>One model's row; the three rate fields are null when <c>enough_data</c> is false.</summary>
internal sealed record ScorecardRowJson(
    string Model, int Edits, int Breaks, bool EnoughData, double? Rate, double? IntervalLow, double? IntervalHigh)
{
    // The last digits of a double can differ between operating systems, so the JSON keeps four decimals.
    private const int Decimals = 4;

    public static ScorecardRowJson From(ScorecardRow row) => new(
        row.Model, row.Edits, row.Breaks, row.Rate is not null, Rounded(row.Rate?.Per100), Rounded(row.Rate?.Low), Rounded(row.Rate?.High));

    private static double? Rounded(double? value) => value is { } number ? Math.Round(number, Decimals) : null;
}

/// <summary>One rule's rows in the JSON.</summary>
internal sealed record ScorecardRuleJson(string RuleId, IReadOnlyList<ScorecardRowJson> Models);

/// <summary>
/// One pair of models in the JSON; <c>result</c> is <c>first_has_fewer_recorded_breaks</c> or <c>not_clear</c>.
/// </summary>
internal sealed record ScorecardComparisonJson(string First, string Second, string Result)
{
    private const string FirstHasFewerRecordedBreaks = "first_has_fewer_recorded_breaks";
    private const string NotClear = "not_clear";

    public static ScorecardComparisonJson From(ScorecardComparison comparison) =>
        new(comparison.First, comparison.Second, comparison.IsClear ? FirstHasFewerRecordedBreaks : NotClear);
}

/// <summary>Source-generated serialisation of the scorecard (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(ScorecardReportJson))]
internal sealed partial class ScorecardJsonContext : JsonSerializerContext;

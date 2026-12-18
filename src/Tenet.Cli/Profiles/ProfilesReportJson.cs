using System.Globalization;
using System.Text.Json.Serialization;
using Tenet.Profiles.Reports;

namespace Tenet.Cli.Profiles;

/// <summary>
/// The JSON of <c>tenet profiles --format json</c>, version 1 (SPEC.md §7.9 Details; DECISIONS W4-f T5.2-4, T5.2-6,
/// T5.2-10; public contract, R-VER-2): <c>{"version":1,"window_days":n,"models":[{"model","rules":[{"rule_id","breaks",
/// "fixes","last_seen"}]}]}</c>, with an empty <c>models</c> list when there is no data.
/// </summary>
internal sealed record ProfilesReportJson(int Version, int WindowDays, IReadOnlyList<ModelProfileJson> Models)
{
    private const int CurrentVersion = 1;

    /// <summary>Version 1 of <paramref name="report"/>.</summary>
    public static ProfilesReportJson From(ModelProfileReport report) => new(
        CurrentVersion,
        report.WindowDays,
        [.. report.Models.Select(model => new ModelProfileJson(
            model.Model,
            [.. model.Rules.Select(rule => new RuleProfileJson(
                rule.RuleId,
                rule.Breaks,
                rule.Fixes,
                rule.LastSeen.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)))]))]);
}

/// <summary>One model's block in the JSON.</summary>
internal sealed record ModelProfileJson(string Model, IReadOnlyList<RuleProfileJson> Rules);

/// <summary>One rule's row in the JSON; <c>last_seen</c> is the full ISO 8601 UTC time, the "O" format (T5.2-6).</summary>
internal sealed record RuleProfileJson(string RuleId, int Breaks, int Fixes, string LastSeen);

/// <summary>Source-generated serialisation of the profiles report (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(ProfilesReportJson))]
internal sealed partial class ProfilesJsonContext : JsonSerializerContext;

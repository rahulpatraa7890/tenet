using System.Text.Json.Nodes;
using Tenet.Cli.Profiles;
using Tenet.Core.Profiles;

namespace Tenet.Cli.Tests.Profiles;

// FR-26, SPEC.md §7.21 Details (DECISIONS W4-f T5.6-1, T5.6-a): the text and the JSON version 1 of
// `tenet profiles --scorecard`.
public sealed class ScorecardRenderingTests
{
    private const string Basis =
        "Compared only on AI edits that a warn or block rule covers; rules added or changed in this time, different kinds of files and sub-agent edits can distort this.";

    private const string NoRanking = "Models are often used for different tasks, so no overall ranking is given.";

    private static readonly Scorecard Sample = new(
        30,
        [
            new("haiku", 12, 1, null),
            new("opus", 200, 5, new(2.5, 0.8117431954, 5.8341660419)),
            new("sonnet", 1000, 100, new(10, 8.136399125, 12.162679379)),
        ],
        [new("no-db", [new("opus", 40, 2, null), new("sonnet", 50, 0, new(0, 0, 7.3777589))])],
        [new("opus", "sonnet", true), new("opus", "gpt", false)]);

    [Fact]
    public void FR26_Text_HoldsTheModels_TheRules_TheComparisons_AndTheNoRankingLine() =>
        Assert.Equal(
            [
                "tenet: model scorecard over the last 30 days, breaks per 100 AI edits.",
                "all rules",
                "  haiku  edits 12  breaks 1  not enough data",
                "  opus  edits 200  breaks 5  rate 2.50  95 % interval 0.81 to 5.83",
                "  sonnet  edits 1000  breaks 100  rate 10.00  95 % interval 8.14 to 12.16",
                "",
                "rule no-db",
                "  opus  edits 40  breaks 2  not enough data",
                "  sonnet  edits 50  breaks 0  rate 0.00  95 % interval 0.00 to 7.38",
                "",
                "fewer breaks recorded per 100 AI edits for opus than for sonnet (intervals do not overlap)",
                "difference between opus and gpt is not clear",
                Basis,
                "",
                NoRanking,
            ],
            ScorecardText.Lines(Sample));

    [Fact]
    public void FR26_Text_WithoutComparisons_StillEndsWithTheNoRankingLine() =>
        Assert.Equal(
            ["tenet: model scorecard over the last 7 days, breaks per 100 AI edits.", "all rules", "  opus  edits 1  breaks 0  not enough data", "", NoRanking],
            ScorecardText.Lines(new Scorecard(7, [new("opus", 1, 0, null)], [], [])));

    [Fact]
    public void FR26_Text_WithNoData_IsOneSentence() =>
        Assert.Equal(["tenet: no scorecard data."], ScorecardText.Lines(new Scorecard(30, [], [], [])));

    // Model names and rule ids come from the database and the repository (R-SEC-9): none may reach the terminal raw.
    [Fact]
    public void FR26_Text_EscapesEveryName()
    {
        const string Hostile = "op\u001b[2Jus\u202e";

        var lines = ScorecardText.Lines(new Scorecard(
            30, [new(Hostile, 1, 0, null)], [new(Hostile, [new(Hostile, 1, 0, null)])], [new(Hostile, Hostile, true), new(Hostile, Hostile, false)]));

        Assert.Equal(7, lines.Sum(line => line.Split(@"op\x1B[2Jus\u{202E}").Length - 1));
        Assert.DoesNotContain(lines, line => line.Contains('\u001b') || line.Contains('\u202e'));
    }

    [Fact]
    public void FR26_Json_Version1_HoldsTheSameNumbers_AndTheComparisons()
    {
        const string Expected =
            """
            {"version":1,"window_days":30,
             "models":[
               {"model":"haiku","edits":12,"breaks":1,"enough_data":false,"rate":null,"interval_low":null,"interval_high":null},
               {"model":"opus","edits":200,"breaks":5,"enough_data":true,"rate":2.5,"interval_low":0.8117,"interval_high":5.8342},
               {"model":"sonnet","edits":1000,"breaks":100,"enough_data":true,"rate":10,"interval_low":8.1364,"interval_high":12.1627}],
             "rules":[{"rule_id":"no-db","models":[
               {"model":"opus","edits":40,"breaks":2,"enough_data":false,"rate":null,"interval_low":null,"interval_high":null},
               {"model":"sonnet","edits":50,"breaks":0,"enough_data":true,"rate":0,"interval_low":0,"interval_high":7.3778}]}],
             "comparisons":[
               {"first":"opus","second":"sonnet","result":"first_has_fewer_recorded_breaks"},
               {"first":"opus","second":"gpt","result":"not_clear"}]}
            """;

        Assert.Equal(Normal(Expected), Normal(ScorecardReportJson.Serialize(Sample)));
    }

    [Fact]
    public void FR26_Json_WithNoData_IsVersion1_WithEmptyLists() =>
        Assert.Equal(
            """{"version":1,"window_days":30,"models":[],"rules":[],"comparisons":[]}""",
            Normal(ScorecardReportJson.Serialize(new Scorecard(30, [], [], []))));

    private static string Normal(string json) => JsonNode.Parse(json)!.ToJsonString();
}

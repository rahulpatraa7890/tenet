using System.Text.Json;
using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Checks.Tests.RuleFiles;

// DECISIONS P3-1 (p): saving reads the written text back and refuses it unless it loads as exactly the rule given.
public sealed class RuleFileComparisonTests
{
    [Fact]
    public void TheSameRule_IsTheSame() => Assert.True(RuleFileComparison.Same(Sample(), Sample()));

    public static TheoryData<string> Changes() =>
    [
        "id", "summary", "rationale", "mode", "learned_from", "commits", "backtest", "approved_by", "approved_at",
        "language", "files", "rule", "rule-type", "fix", "message", "check-id",
    ];

    [Theory]
    [MemberData(nameof(Changes))]
    public void FR19_AnyDifference_IsNotTheSame(string change)
    {
        var rule = Sample();
        var changed = change switch
        {
            "id" => rule with { Id = "other" },
            "summary" => rule with { Summary = "Other." },
            "rationale" => rule with { Rationale = rule.Rationale + "\n" },
            "mode" => rule with { Mode = RuleMode.Block },
            "learned_from" => rule with { LearnedFrom = [new WordsOrigin("you")] },
            "commits" => rule with { LearnedFrom = [new SilentGitOrigin(["a1b2c3d", "e4f5a6b"])] },
            "backtest" => rule with { Backtest = new RuleBacktest(2, 0) },
            "approved_by" => rule with { ApprovedBy = "me" },
            "approved_at" => rule with { ApprovedAt = new DateOnly(2026, 12, 12) },
            "language" => rule with { Check = rule.Check with { Language = "javascript" } },
            "files" => rule with { Check = rule.Check with { Files = ["src/*.ts", "lib/*.ts"] } },
            "rule" => rule with { Check = rule.Check with { Rule = Json("""{"pattern":"other"}""") } },
            "rule-type" => rule with { Check = rule.Check with { Rule = Json("""{"pattern":"a","nthChild":"1"}""") } },
            "fix" => rule with { Fix = "x" },
            "message" => rule with { Message = "Other." },
            _ => rule with { Check = rule.Check with { RuleId = "other" } },
        };

        Assert.False(RuleFileComparison.Same(rule, changed));
    }

    private static RuleFile Sample() => new(
        "a-rule",
        "Summary.",
        "Rationale.",
        RuleMode.Warn,
        [new SilentGitOrigin(["a1b2c3d"])],
        new RuleBacktest(1, 0),
        "you",
        new DateOnly(2026, 12, 11),
        new RuleCheck("a-rule", "typescript", ["src/*.ts"], Json("""{"pattern":"a","nthChild":1}""")),
        null,
        "Message.");

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

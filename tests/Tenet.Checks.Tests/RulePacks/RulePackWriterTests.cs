using System.Text.Json;
using Tenet.Checks.RulePacks;
using Tenet.Core.Checks;
using static VerifyXunit.Verifier;

namespace Tenet.Checks.Tests.RulePacks;

/// <summary>
/// A written rule pack (SPEC.md §5.8; FR-25): the fields of §5.8 in its order, read back as the same pack, scalar types of
/// the rule object and every case kept (R-TEST-5).
/// </summary>
public sealed class RulePackWriterTests
{
    [Fact]
    public Task FR25_AWrittenPack_MatchesItsSnapshot() =>
        Verify(RulePackWriter.Write(Sample())).UseFileName("RulePack.written");

    [Fact]
    public void FR25_AWrittenPack_ReadsBackAsTheSamePack()
    {
        var pack = Sample();

        var read = RulePackParser.Parse(RulePackWriter.Write(pack));

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.Equal(pack.Name, read.Value.Name);
        Assert.Equal(pack.Rules.Count, read.Value.Entries.Count);
        Assert.All(pack.Rules.Zip(read.Value.Entries), pair => Assert.True(RulePackWriter.Same(pair.First, pair.Second.Rule!)));
    }

    // Cases that a plain or block scalar cannot hold, and a rule object with every scalar type.
    [Fact]
    public void FR25_AwkwardCasesAndScalarTypes_ReadBackUnchanged()
    {
        using var rule = JsonDocument.Parse("""{"any":[{"pattern":"true"},{"nthChild":2},{"regex":"^\\s+$"},{"kind":"null"}]}""");
        var awkward = Sample() with
        {
            Rules =
            [
                new PackedRule(
                    "awkward",
                    "Summary: with a colon",
                    "Line one.\nLine two.",
                    new RuleCheck("awkward", "typescript", ["src/**/*.ts", "*.tsx"], rule.RootElement.Clone()),
                    null,
                    "123",
                    ["  leading spaces", "trailing blank lines\n\n\n", "a\r\nwindows line"],
                    ["null", "- a list item", "#comment", "tab\there"]),
            ],
        };

        var read = RulePackParser.Parse(RulePackWriter.Write(awkward));

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.True(RulePackWriter.Same(awkward.Rules[0], read.Value.Entries[0].Rule!));
    }

    [Fact]
    public void FR25_AWrittenPack_HasLineFeedsOnly()
    {
        Assert.DoesNotContain('\r', RulePackWriter.Write(Sample()));
    }

    // R-CODE-12: the writer keeps the order it is given; the exporter sorts by id.
    [Fact]
    public void FR25_TheRules_AreWrittenInTheOrderGiven()
    {
        var pack = Sample() with { Rules = [Rule("b-rule"), Rule("a-rule")] };

        var read = RulePackParser.Parse(RulePackWriter.Write(pack));

        Assert.Equal(["b-rule", "a-rule"], read.Value.Entries.Select(entry => entry.RuleId));
    }

    private static RulePack Sample() => new("acme-backend-rules", new DateOnly(2026, 11, 25), [Rule("db-via-repository", fix: "orderRepository.$METHOD($$$)")]);

    private static PackedRule Rule(string id, string? fix = null)
    {
        using var rule = JsonDocument.Parse("""{"pattern":"db.$METHOD($$$)"}""");
        return new PackedRule(
            id,
            "Route files must not call the database directly; use the repository layer.",
            "Keeps queries in one place so they can be tested and changed without touching routes.",
            new RuleCheck(id, "typescript", ["src/routes/**/*.ts"], rule.RootElement.Clone()),
            fix,
            "Database access belongs in src/repositories/.",
            ["orderRepository.list();"],
            ["db.query(1);", "db.query(\n  2,\n);\n"]);
    }
}

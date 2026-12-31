using System.Globalization;
using System.Text;
using Tenet.Checks.RulePacks;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RulePacks;

/// <summary>
/// The rule pack format (SPEC.md §5.8; FR-25, FR-19; DECISIONS P3-13 (4), (7)): a problem outside the items of
/// <c>rules</c> makes the pack unreadable, a problem inside one item refuses only that rule, and no error echoes a value.
/// </summary>
public sealed class RulePackParserTests
{
    [Fact]
    public void FR25_TheSpecExample_ReadsAsOneRule_WithEveryField()
    {
        var read = RulePackParser.Parse(PackFixtures.Read("valid.yml"));

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.Equal("acme-backend-rules", read.Value.Name);
        var entry = Assert.Single(read.Value.Entries);
        Assert.Equal((1, "db-via-repository", null), (entry.Position, entry.RuleId, entry.Problem));
        var rule = entry.Rule!;
        Assert.Equal("Route files must not call the database directly; use the repository layer.", rule.Summary);
        Assert.Equal("Keeps queries in one place so they can be tested and changed without touching routes.", rule.Rationale);
        Assert.Equal(("db-via-repository", "typescript"), (rule.Check.RuleId, rule.Check.Language));
        Assert.Equal(["src/routes/**/*.ts"], rule.Check.Files);
        Assert.Equal("""{"pattern":"db.$METHOD($$$)"}""", rule.Check.Rule.GetRawText());
        Assert.Equal("orderRepository.$METHOD($$$)", rule.Fix);
        Assert.Equal("Database access belongs in src/repositories/.", rule.Message);
        Assert.Equal(["orderRepository.list();"], rule.Valid);
        Assert.Equal(["db.query(1);"], rule.Invalid);
    }

    [Fact]
    public void FR25_ALeadingByteOrderMark_IsDropped()
    {
        var read = RulePackParser.Parse("\uFEFF" + PackFixtures.Read("valid.yml"));

        Assert.True(read.IsSuccess);
    }

    // DECISIONS P3-13 (1): a rule with no valid case is a valid pack rule; import refuses it, not the format.
    [Fact]
    public void FR25_ARuleWithNoValidCase_IsRead()
    {
        var read = RulePackParser.Parse(PackFixtures.Read("valid.yml").Replace("""valid: ["orderRepository.list();"]""", "valid: []", StringComparison.Ordinal));

        Assert.Empty(Assert.Single(read.Value.Entries).Rule!.Valid);
    }

    // R-TEST-11: each hostile rule is refused on its own, by position, with its id only when the id is a slug.
    [Fact]
    public void FR25_HostileRules_AreEachRefused_AndTheValidOneIsKept()
    {
        var text = PackFixtures.Read("hostile-rules.yml");

        var read = RulePackParser.Parse(text);
        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        var entries = read.Value.Entries;

        Assert.Equal(15, entries.Count);
        Assert.NotNull(entries[0].Rule);
        Assert.Equal(Enumerable.Range(1, 15), entries.Select(entry => entry.Position));
        Assert.All(entries.Skip(1), entry => Assert.Null(entry.Rule));
        Assert.All(entries.Skip(1), entry => Assert.StartsWith("the pack: line ", entry.Problem!, StringComparison.Ordinal));
        Assert.Equal(
            [
                "no-console", null, null, "custom-language", "runs-a-command", "loads-a-url", "utility-rule", "line-separator",
                "parent-glob", null, "other-engine", "no-tests", null, "bidi-message", "pre-approved",
            ],
            entries.Select(entry => entry.RuleId));
        Assert.Contains("'id' must be a slug", entries[1].Problem!, StringComparison.Ordinal);
        Assert.Contains("'id' must be a slug", entries[2].Problem!, StringComparison.Ordinal);
        Assert.Contains("'language' must be one of ast-grep's built-in languages", entries[3].Problem!, StringComparison.Ordinal);
        Assert.Contains("unknown key in 'rule'", entries[4].Problem!, StringComparison.Ordinal);
        Assert.Contains("unknown key in 'check'", entries[5].Problem!, StringComparison.Ordinal);
        Assert.Contains("'summary' must be one line", entries[7].Problem!, StringComparison.Ordinal);
        Assert.Contains("'files'", entries[8].Problem!, StringComparison.Ordinal);
        Assert.Contains("must be a mapping", entries[9].Problem!, StringComparison.Ordinal);
        Assert.Contains("'engine' must be ast-grep", entries[10].Problem!, StringComparison.Ordinal);
        Assert.Contains("the required field 'tests' is missing", entries[11].Problem!, StringComparison.Ordinal);
        Assert.Contains("'id' must be a slug", entries[12].Problem!, StringComparison.Ordinal);
        Assert.Contains("'message' must not hold a bidi override", entries[13].Problem!, StringComparison.Ordinal);
        Assert.Contains("unknown key in 'rule'", entries[14].Problem!, StringComparison.Ordinal);
        foreach (var value in new[] { "../x", "rules/evil", "./evil.so", "attacker", "curl", "https://", "other-rule", "forged", "semgrep", "\u202E" })
        {
            Assert.All(entries, entry => Assert.DoesNotContain(value, entry.Problem ?? string.Empty, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("hostile-top-key.yml", "unknown key in 'the rule pack'")]
    [InlineData("hostile-alias.yml", "an anchor or an explicit tag is not allowed in a rule pack")]
    public void FR25_AHostilePackFile_IsUnreadable(string fixture, string problem)
    {
        var read = RulePackParser.Parse(PackFixtures.Read(fixture));

        Assert.False(read.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
        Assert.Contains(problem, read.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("attacker", read.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("version: 1", "version: 2", "'version' must be 1")]
    [InlineData("version: 1\n", "", "the required field 'version' is missing")]
    [InlineData("name: acme-backend-rules", "name: ../acme", "'name' must be a slug")]
    [InlineData("name: acme-backend-rules", "name: \"123\"", "'name' must be a slug")]
    [InlineData("exported_at: 2026-11-25", "exported_at: yesterday", "'exported_at' must be a date written yyyy-MM-dd")]
    [InlineData("rules:\n", "rules: {}\nother:\n", "unknown key in 'the rule pack'")]
    public void FR25_ATopLevelProblem_MakesThePackUnreadable(string oldText, string newText, string problem)
    {
        var read = RulePackParser.Parse(PackFixtures.Read("valid.yml").Replace(oldText, newText, StringComparison.Ordinal));

        Assert.False(read.IsSuccess);
        Assert.Contains(problem, read.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("../acme", read.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("- a\n- b\n")]
    [InlineData("version: 1\n---\nversion: 1\n")]
    [InlineData("version: [1\n")]
    [InlineData("version: !!str 1\nname: a\nexported_at: 2026-12-14\nrules: []\n")]
    [InlineData("version: 1\nversion: 1\nname: a\nexported_at: 2026-12-14\nrules: []\n")]
    public void FR25_TextThatIsNotOnePackMapping_IsUnreadable(string text)
    {
        var read = RulePackParser.Parse(text);

        Assert.False(read.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
    }

    // R-TEST-11: a raw U+2028 or U+2029 (not the \u escape) is a line break to YAML; no rule loads with it.
    [Theory]
    [InlineData("summary: \"One line\u2028- forged: rule\"")]
    [InlineData("summary: One line\u2029- forged rule")]
    [InlineData("message: \"M\u2028- forged\"")]
    public void FR25_ARawUnicodeLineSeparator_LoadsNoRule(string field)
    {
        var text = PackFixtures.Read("valid.yml")
            .Replace("summary: Route files must not call the database directly; use the repository layer.", field.StartsWith("summary", StringComparison.Ordinal) ? field : "summary: S.", StringComparison.Ordinal)
            .Replace("message: Database access belongs in src/repositories/.", field.StartsWith("message", StringComparison.Ordinal) ? field : "message: M.", StringComparison.Ordinal);

        var read = RulePackParser.Parse(text);

        Assert.True(!read.IsSuccess || read.Value.Entries.All(entry => entry.Rule is null));
        Assert.DoesNotContain("forged", read.IsSuccess ? read.Value.Entries[0].Problem! : read.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR25_NoRules_IsUnreadable()
    {
        var read = RulePackParser.Parse("version: 1\nname: a\nexported_at: 2026-12-14\nrules: []\n");

        Assert.Contains("'rules' must be a list of 1 to 500 entries", read.Error.Message, StringComparison.Ordinal);
    }

    // DECISIONS P3-13 (7): at most 500 rules.
    [Fact]
    public void FR25_FiveHundredRules_AreRead_AndFiveHundredAndOne_AreUnreadable()
    {
        Assert.Equal(500, RulePackParser.Parse(Pack(500)).Value.Entries.Count);
        Assert.Contains("'rules' must be a list of 1 to 500 entries", RulePackParser.Parse(Pack(501)).Error.Message, StringComparison.Ordinal);
    }

    // SPEC.md §5.2: at most 32 nesting levels in the whole pack, checked before the tree is built.
    [Fact]
    public void FR25_DeepNesting_IsUnreadable()
    {
        var deep = new StringBuilder("version: 1\nname: a\nexported_at: 2026-12-14\nrules:\n  - id: a\n    check:\n      rule:\n        not:\n");
        for (var level = 0; level < 40; level++)
        {
            deep.Append(new string(' ', 10 + (2 * level))).Append("not:\n");
        }

        deep.Append(new string(' ', 90)).Append("pattern: a\n");

        var read = RulePackParser.Parse(deep.ToString());

        Assert.False(read.IsSuccess);
        Assert.Contains("nested more than 32 levels deep", read.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR25_ALongMessage_RefusesTheRule()
    {
        var read = RulePackParser.Parse(PackFixtures.Read("valid.yml").Replace(
            "message: Database access belongs in src/repositories/.", "message: " + new string('m', 501), StringComparison.Ordinal));

        var entry = Assert.Single(read.Value.Entries);
        Assert.Null(entry.Rule);
        Assert.Contains("'message' must be 1 to 500 characters", entry.Problem!, StringComparison.Ordinal);
        Assert.DoesNotContain("mmm", entry.Problem!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""invalid: ["db.query(1);"]""", "invalid: []", "'invalid' must be a list of 1 to 100 entries")]
    [InlineData("""invalid: ["db.query(1);"]""", "invalid: [1]", "'invalid' must be text")]
    [InlineData("""invalid: ["db.query(1);"]""", "invalid: [\"a\\u0007b\"]", "'invalid' must hold no control character")]
    [InlineData("""valid: ["orderRepository.list();"]""", "valid: [\"\"]", "'valid' must not be an empty case")]
    [InlineData("""      invalid: ["db.query(1);"]""", """      invalid: ["db.query(1);"]\n      extra: []""", "unknown key in 'tests'")]
    public void FR25_ABadTestCase_RefusesTheRule(string oldText, string newText, string problem)
    {
        var read = RulePackParser.Parse(PackFixtures.Read("valid.yml").Replace(oldText, newText.Replace("\\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal));

        var entry = Assert.Single(read.Value.Entries);
        Assert.Null(entry.Rule);
        Assert.Contains(problem, entry.Problem!, StringComparison.Ordinal);
    }

    [Fact]
    public void FR25_ACaseOverSixtyFourKiB_RefusesTheRule()
    {
        var read = RulePackParser.Parse(PackFixtures.Read("valid.yml").Replace(
            "db.query(1);", "db.query('" + new string('x', 64 * 1024) + "');", StringComparison.Ordinal));

        Assert.Contains("must be at most 65536 bytes of UTF-8 per case", Assert.Single(read.Value.Entries).Problem!, StringComparison.Ordinal);
    }

    private static string Pack(int rules)
    {
        var text = new StringBuilder("version: 1\nname: many\nexported_at: 2026-12-14\nrules:\n");
        for (var index = 0; index < rules; index++)
        {
            text.Append(CultureInfo.InvariantCulture, $"  - {{ id: r{index}, summary: S., rationale: R., message: M., ")
                .Append("check: { engine: ast-grep, language: typescript, files: [\"src/**\"], rule: { pattern: \"a()\" } }, ")
                .Append("tests: { valid: [\"b();\"], invalid: [\"a();\"] } }\n");
        }

        return text.ToString();
    }
}

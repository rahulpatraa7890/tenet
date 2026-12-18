using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RuleFiles;

// SPEC.md §7.5 step 2 ("the rule file loads against §5.3") and DECISIONS P3-5 (c): a generated candidate's fields are
// checked with exactly the rules of a rule file, outside one. A refused candidate is RuleInvalid and names no value.
public sealed class CandidateRuleParserTests
{
    private const string Secret = "sk-ant-api03-SECRETVALUE0123456789";

    private static readonly CandidateRuleText Valid = new(
        "db-via-repository",
        "Route files must not call the database directly.",
        "Keeps queries in one place.",
        "typescript",
        ["src/routes/**/*.ts"],
        "any:\n  - pattern: db.$METHOD($$$)\n  - kind: import_statement\n    has:\n      field: source\n      regex: db\nnthChild: 1\n",
        "Move this call into a repository function.\nThen call that from the route.");

    private readonly CandidateRuleParser parser = new();

    [Fact]
    public void FR07_AValidCandidate_GivesItsRuleCheck_WithScalarTypesKept()
    {
        var check = parser.Parse(Valid).Value;

        Assert.Equal(("db-via-repository", "typescript"), (check.RuleId, check.Language));
        Assert.Equal(["src/routes/**/*.ts"], check.Files);
        RuleFileParserTests.AssertJson(
            """{"any":[{"pattern":"db.$METHOD($$$)"},{"kind":"import_statement","has":{"field":"source","regex":"db"}}],"nthChild":1}""",
            check.Rule);
    }

    // SPEC.md §7.7 (DECISIONS P3-9 (q)): approval parses the stored check body, which is the validated rule object as JSON
    // text; it reads back as the same rule, scalar types kept.
    [Fact]
    public void FR09_AStoredJsonCheckBody_ParsesAsTheSameRule()
    {
        var stored = parser.Parse(Valid).Value.Rule.GetRawText();

        var again = parser.Parse(Valid with { RuleYaml = stored }).Value;

        Assert.Equal(stored, again.Rule.GetRawText());
    }

    // SPEC.md §7.5: a candidate that passes loads as a rule file with the same check once a developer approves it.
    [Fact]
    public void FR07_AValidCandidate_WrittenAsARuleFile_LoadsWithTheSameCheck()
    {
        var check = parser.Parse(Valid).Value;
        var file = new RuleFile(
            Valid.RuleId, Valid.Summary, Valid.Rationale, RuleMode.Warn, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you",
            new DateOnly(2026, 12, 11), check, null, Valid.Message);

        var loaded = RuleFileParser.Parse(RuleFileWriter.Write(file), Valid.RuleId);

        Assert.True(loaded.IsSuccess, loaded.IsSuccess ? null : loaded.Error.Message);
        Assert.True(RuleFileComparison.Same(file, loaded.Value));
    }

    public static TheoryData<string, Func<CandidateRuleText, CandidateRuleText>> Refused => new()
    {
        { "id not a slug", c => c with { RuleId = "../x" } },
        { "id too long", c => c with { RuleId = new string('a', 65) } },
        { "id a device name", c => c with { RuleId = "nul" } },
        { "id only digits", c => c with { RuleId = "2024" } },
        { "summary empty", c => c with { Summary = "" } },
        { "summary two lines", c => c with { Summary = "a\nb" } },
        { "summary too long", c => c with { Summary = new string('a', 201) } },
        { "summary hidden character", c => c with { Summary = "a‮b" } },
        { "rationale too long", c => c with { Rationale = new string('a', 1001) } },
        { "rationale control character", c => c with { Rationale = "a\u0007" } },
        { "message too long", c => c with { Message = new string('a', 501) } },
        { "message empty", c => c with { Message = "" } },
        { "language alias", c => c with { Language = "ts" } },
        { "language unknown", c => c with { Language = Secret } },
        { "no globs", c => c with { Files = [] } },
        { "too many globs", c => c with { Files = [.. Enumerable.Repeat("a/**", 51)] } },
        { "glob leaves the repository", c => c with { Files = ["../" + Secret] } },
        { "glob absolute", c => c with { Files = ["/etc/x"] } },
        { "glob backslash", c => c with { Files = ["src\\x"] } },
        { "rule utility key", c => c with { RuleYaml = "matches: " + Secret + "\n" } },
        { "rule unknown key", c => c with { RuleYaml = "pattern: x\nseverity: error\n" } },
        { "rule not a mapping", c => c with { RuleYaml = "- pattern: x\n" } },
        { "rule a scalar", c => c with { RuleYaml = Secret } },
        { "rule empty", c => c with { RuleYaml = "" } },
        { "rule two documents", c => c with { RuleYaml = "pattern: x\n---\npattern: y\n" } },
        { "rule anchor", c => c with { RuleYaml = "pattern: &a x\nnot:\n  pattern: *a\n" } },
        { "rule tag", c => c with { RuleYaml = "pattern: !!str x\n" } },
        { "rule duplicate key", c => c with { RuleYaml = "pattern: x\npattern: y\n" } },
        { "rule not YAML", c => c with { RuleYaml = "pattern: [x\n" } },
        { "rule infinity", c => c with { RuleYaml = "nthChild: .inf\n" } },
        { "rule nested too deep", c => c with { RuleYaml = Nested(31) } },
        { "fix empty", c => c with { Fix = "" } },
        { "fix too long", c => c with { Fix = Secret + new string('a', 2001 - Secret.Length) } },
        { "fix control character", c => c with { Fix = Secret + "\u0007" } },
        { "fix carriage return", c => c with { Fix = Secret + "\r\n" } },
        { "fix hidden character", c => c with { Fix = Secret + "‮" } },
    };

    // SPEC.md §5.3, §7.19 step 1: check.fix is plain text of at most 2,000 characters that may hold line feeds and tabs.
    [Fact]
    public void FR24_AFixOfPlainTextUpTo2000Characters_IsAccepted_AndNoFixIsAccepted()
    {
        Assert.True(parser.Parse(Valid with { Fix = "orderRepository.$METHOD($$$)\n\t// moved" }).IsSuccess);
        Assert.True(parser.Parse(Valid with { Fix = new string('a', 2000) }).IsSuccess);
        Assert.True(parser.Parse(Valid with { Fix = null }).IsSuccess);
    }

    [Fact]
    public void FR24_ARefusedFix_IsNamedAsTheFix()
    {
        var message = parser.Parse(Valid with { Fix = new string('a', 2001) }).Error.Message;

        Assert.Contains("'fix' must be 1 to 2000 characters.", message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void FR07_ACandidateBreakingAFieldRule_IsRefused_WithoutEchoingValues(string why, Func<CandidateRuleText, CandidateRuleText> change)
    {
        var parsed = parser.Parse(change(Valid));

        Assert.False(parsed.IsSuccess, why);
        Assert.Equal(ErrorCode.RuleInvalid, parsed.Error.Code);
        Assert.DoesNotContain(Secret, parsed.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("../", parsed.Error.Message, StringComparison.Ordinal);
    }

    // DECISIONS G3-b: an id of only digits would be read as a candidate id by `tenet backtest`; the reason says so.
    [Fact]
    public void FR07_ACandidateWhoseIdIsOnlyDigits_IsRefused_SayingWhy()
    {
        var parsed = parser.Parse(Valid with { RuleId = "123" });

        Assert.False(parsed.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, parsed.Error.Code);
        Assert.Contains("not only digits", parsed.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("123", parsed.Error.Message, StringComparison.Ordinal);
    }

    // DECISIONS P3-5 (c): the rule object sits three levels deep in a rule file, so it may nest 30 levels on its own.
    [Fact]
    public void FR07_ARuleNestedAsDeepAsARuleFileAllows_IsAccepted()
    {
        Assert.True(parser.Parse(Valid with { RuleYaml = Nested(30) }).IsSuccess);
    }

    // Review of T3.5 (DECISIONS P3-2 h, P3-5 c): the parser itself refuses a rule object over 12,000 characters, without
    // echoing it.
    [Fact]
    public void FR07_ARuleObjectOver12000Characters_IsRefused_WithoutEchoingIt()
    {
        var atLimit = "pattern: " + new string('x', 12_000 - "pattern: ".Length);
        var over = "pattern: " + Secret + new string('x', 12_001 - "pattern: ".Length - Secret.Length);

        Assert.True(parser.Parse(Valid with { RuleYaml = atLimit }).IsSuccess);
        var refused = parser.Parse(Valid with { RuleYaml = over });
        Assert.Equal(ErrorCode.RuleInvalid, refused.Error.Code);
        Assert.Contains("12000", refused.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, refused.Error.Message, StringComparison.Ordinal);
    }

    // Review of T3.5: a candidate's errors name the generated rule, not a rule file.
    [Theory]
    [InlineData("pattern: &a x\nnot:\n  pattern: *a\n")]
    [InlineData("pattern: !!str x\n")]
    [InlineData("pattern: [x\n")]
    public void FR07_ACandidatesYamlErrors_NameTheGeneratedRule(string ruleYaml)
    {
        var message = parser.Parse(Valid with { RuleYaml = ruleYaml }).Error.Message;

        Assert.StartsWith("the generated rule:", message, StringComparison.Ordinal);
        Assert.DoesNotContain("rule file", message, StringComparison.Ordinal);
        Assert.DoesNotContain("the file", message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR07_ACandidateNestedTooDeep_NamesTheGeneratedRule()
    {
        var message = parser.Parse(Valid with { RuleYaml = Nested(31) }).Error.Message;

        Assert.Contains("the generated rule is nested more than 30 levels deep", message, StringComparison.Ordinal);
    }

    // A rule that nests `not` n levels deep: n mappings.
    private static string Nested(int depth)
    {
        var text = new System.Text.StringBuilder();
        for (var level = 0; level < depth - 1; level++)
        {
            text.Append(new string(' ', level * 2)).Append("not:\n");
        }

        return text.Append(new string(' ', (depth - 1) * 2)).Append("pattern: x\n").ToString();
    }
}

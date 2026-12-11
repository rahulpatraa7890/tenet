using System.Text.Json;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Checks.Tests.RuleFiles;

// SPEC.md §5.3 (DECISIONS P3-1 n, o): a saved rule file has the fields in the table's order, and loads back to the same
// rule, scalar types of the rule object included.
public sealed class RuleFileWriterTests
{
    [Fact]
    public void FR19_AWrittenRule_LoadsBackUnchanged()
    {
        var rule = RuleFileParser.Parse(RuleYaml.Valid, RuleYaml.Id).Value;

        var again = RuleFileParser.Parse(RuleFileWriter.Write(rule), RuleYaml.Id).Value;

        AssertSameRule(rule, again);
    }

    // The same bytes on every OS, so a rule saved on Windows does not show as changed elsewhere.
    [Fact]
    public void AWrittenRule_HasLineFeedsOnly()
    {
        var rule = RuleFileParser.Parse(RuleYaml.Valid, RuleYaml.Id).Value with { Rationale = "Line one.\nLine two." };

        Assert.DoesNotContain('\r', RuleFileWriter.Write(rule));
    }

    [Fact]
    public void TheFields_AreWrittenInTheOrderOfTheSpecTable()
    {
        var rule = RuleFileParser.Parse(RuleYaml.With("  rule:\n", "  fix: x\n  rule:\n"), RuleYaml.Id).Value;

        var lines = RuleFileWriter.Write(rule).ReplaceLineEndings("\n").Split('\n');
        static string Key(string line) => line.TrimStart()[..line.TrimStart().IndexOf(':', StringComparison.Ordinal)];

        var top = lines.Where(line => line.Length > 0 && char.IsLetter(line[0])).Select(Key);
        var check = lines.SkipWhile(line => line != "check:").Skip(1)
            .TakeWhile(line => line.StartsWith("  ", StringComparison.Ordinal))
            .Where(line => char.IsLetter(line[2]))
            .Select(Key);

        Assert.Equal(["id", "summary", "rationale", "mode", "learned_from", "backtest", "approved_by", "approved_at", "check", "message"], top);
        Assert.Equal(["engine", "language", "files", "rule", "fix"], check);
    }

    // A quoted "1" stays a string and a plain 1 stays a number; text that reads as a number, boolean or null is quoted.
    [Fact]
    public void FR19_ScalarTypes_SurviveARoundTrip()
    {
        var text = RuleYaml.WithRule(
            """
            kind: "true"
            regex: "1"
            nthChild: {position: 1, reverse: false, ofRule: {kind: "null"}}
            has: {pattern: "~", stopBy: end, field: "0x1F"}
            range: {start: {line: 0, column: -2}, end: {line: 1.5, column: 3e2}}
            precedes: {kind: null, regex: "1e3"}
            follows: {regex: ""}
            """);
        var rule = RuleFileParser.Parse(text, RuleYaml.Id).Value;

        var again = RuleFileParser.Parse(RuleFileWriter.Write(rule), RuleYaml.Id).Value;

        RuleFileParserTests.AssertJson(
            """{"kind":"true","regex":"1","nthChild":{"position":1,"reverse":false,"ofRule":{"kind":"null"}},"has":{"pattern":"~","stopBy":"end","field":"0x1F"},"range":{"start":{"line":0,"column":-2},"end":{"line":1.5,"column":3e2}},"precedes":{"kind":null,"regex":"1e3"},"follows":{"regex":""}}""",
            again.Check.Rule);
    }

    [Fact]
    public void TextThatLooksLikeANumber_RoundTripsAsText()
    {
        var rule = RuleFileParser.Parse(
            RuleYaml.With("commits: [a1b2c3d, e4f5a6b, 9c8d7e6]", "commits: [\"1234567\", \"1e10000\"]").Replace("approved_by: you", "approved_by: \"2026\"", StringComparison.Ordinal),
            RuleYaml.Id).Value;

        var again = RuleFileParser.Parse(RuleFileWriter.Write(rule), RuleYaml.Id).Value;

        Assert.Equal(["1234567", "1e10000"], Assert.IsType<SilentGitOrigin>(again.LearnedFrom[0]).Commits);
        Assert.Equal("2026", again.ApprovedBy);
    }

    // Review of T3.1: block scalars with leading spaces and trailing blank lines, and text that needs quoting, must load
    // back exactly (DECISIONS P3-1 p).
    [Theory]
    [InlineData("  indented first line\nsecond line\n")]
    [InlineData("line\n\n\n")]
    [InlineData("no final line feed\nsecond")]
    [InlineData("\nstarts with a line feed")]
    [InlineData("tab\tinside\n\tand leading\n")]
    [InlineData("trailing spaces   \nnext   ")]
    [InlineData("- looks like a list\n# and a comment")]
    [InlineData("key: value\n  nested: x")]
    [InlineData("'single' and \"double\" quotes\n")]
    [InlineData("  ")]
    public void FR19_TrickyLongText_RoundTripsExactly(string text)
    {
        var rule = RuleFileParser.Parse(RuleYaml.Valid, RuleYaml.Id).Value with { Rationale = text, Message = text, Fix = text };

        var again = RuleFileParser.Parse(RuleFileWriter.Write(rule), RuleYaml.Id);

        Assert.True(again.IsSuccess, again.IsSuccess ? null : again.Error.Message);
        Assert.True(RuleFileComparison.Same(rule, again.Value), RuleFileWriter.Write(rule));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("~")]
    [InlineData("0x1F")]
    [InlineData("1e3")]
    [InlineData(".inf")]
    [InlineData("- dash")]
    [InlineData("#hash")]
    [InlineData("a: b")]
    [InlineData("@at")]
    [InlineData("`tick`")]
    [InlineData("&anchor")]
    [InlineData("*alias")]
    [InlineData("!tag")]
    [InlineData("%percent")]
    [InlineData("{brace}")]
    [InlineData("[bracket]")]
    [InlineData(" leading space")]
    [InlineData("trailing space ")]
    [InlineData("it's")]
    public void FR19_OneLineTextThatNeedsQuoting_RoundTripsExactly(string text)
    {
        var rule = RuleFileParser.Parse(RuleYaml.Valid, RuleYaml.Id).Value with
        {
            Summary = text,
            ApprovedBy = text,
            LearnedFrom = [new WordsOrigin(text)],
            Check = RuleFileParser.Parse(RuleYaml.Valid, RuleYaml.Id).Value.Check with { Files = ["src/" + text.Trim()] },
        };

        var again = RuleFileParser.Parse(RuleFileWriter.Write(rule), RuleYaml.Id);

        Assert.True(again.IsSuccess, again.IsSuccess ? null : again.Error.Message);
        Assert.True(RuleFileComparison.Same(rule, again.Value), RuleFileWriter.Write(rule));
    }

    [Fact]
    public void MultiLineTextAndEveryOriginKind_RoundTrip()
    {
        using var ruleObject = JsonDocument.Parse("""{"pattern":"console.log($$$)"}""");
        var rule = new RuleFile(
            "no-console-log",
            "No console.log in shipped code: it leaks data.",
            "Logs went to production twice.\nUse the logger instead.",
            RuleMode.Block,
            [new SilentGitOrigin(["a1b2c3d"]), new ChatOrigin("0f3c2a9e-7b41"), new WordsOrigin("Ana Lima"), new ImportedOrigin("acme", "no-log")],
            new RuleBacktest(0, 12),
            "Ana Lima",
            new DateOnly(2026, 12, 11),
            new RuleCheck("no-console-log", "javascript", ["src/**/*.js", "lib/*.mjs"], ruleObject.RootElement.Clone()),
            "logger.info($$$)",
            "Use logger.info.\n\tIt is redacted.\n");

        var again = RuleFileParser.Parse(RuleFileWriter.Write(rule), "no-console-log").Value;

        AssertSameRule(rule, again);
    }

    private static void AssertSameRule(RuleFile expected, RuleFile actual)
    {
        Assert.Equal(
            (expected.Id, expected.Summary, expected.Rationale, expected.Mode, expected.Backtest, expected.ApprovedBy, expected.ApprovedAt, expected.Fix, expected.Message),
            (actual.Id, actual.Summary, actual.Rationale, actual.Mode, actual.Backtest, actual.ApprovedBy, actual.ApprovedAt, actual.Fix, actual.Message));
        Assert.Equal(expected.LearnedFrom.Count, actual.LearnedFrom.Count);
        foreach (var (left, right) in expected.LearnedFrom.Zip(actual.LearnedFrom))
        {
            if (left is SilentGitOrigin silent)
            {
                Assert.Equal(silent.Commits, Assert.IsType<SilentGitOrigin>(right).Commits);
            }
            else
            {
                Assert.Equal(left, right);
            }
        }

        Assert.Equal((expected.Check.RuleId, expected.Check.Language), (actual.Check.RuleId, actual.Check.Language));
        Assert.Equal(expected.Check.Files, actual.Check.Files);
        Assert.True(JsonElement.DeepEquals(expected.Check.Rule, actual.Check.Rule), actual.Check.Rule.GetRawText());
    }
}

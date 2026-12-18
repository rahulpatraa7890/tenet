using System.Text.Json;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RuleFiles;

// SPEC.md §5.3 and DECISIONS P3-1: a rule file is data only (FR-19, R-SEC-11). Every hostile fixture is refused with a
// config error that names no value (R-ERR-5).
public sealed class RuleFileParserTests
{
    private const string Secret = "sk-ant-api03-SECRETVALUE0123456789";

    [Fact]
    public void FR19_TheArchitectureExample_Loads()
    {
        var rule = Parse(RuleYaml.Valid).Value;

        Assert.Equal(RuleYaml.Id, rule.Id);
        Assert.Equal("Route files must not call the database directly; use the repository layer.", rule.Summary);
        Assert.Equal("Keeps queries in one place so they can be tested and changed without touching routes.", rule.Rationale);
        Assert.Equal(RuleMode.Warn, rule.Mode);
        Assert.Equal(["a1b2c3d", "e4f5a6b", "9c8d7e6"], Assert.IsType<SilentGitOrigin>(rule.LearnedFrom[0]).Commits);
        Assert.Equal("0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20", Assert.IsType<ChatOrigin>(rule.LearnedFrom[1]).Session);
        Assert.Equal(new RuleBacktest(7, 0), rule.Backtest);
        Assert.Equal("you", rule.ApprovedBy);
        Assert.Equal(new DateOnly(2026, 11, 25), rule.ApprovedAt);
        Assert.Equal(RuleYaml.Id, rule.Check.RuleId);
        Assert.Equal("typescript", rule.Check.Language);
        Assert.Equal(["src/routes/**/*.ts"], rule.Check.Files);
        Assert.Null(rule.Fix);
        Assert.Equal(
            "Database access belongs in src/repositories/. Move this call into a repository function and call that from the route.\n",
            rule.Message);
        AssertJson(
            """{"any":[{"kind":"import_statement","has":{"field":"source","regex":"(/|[\"'])db(/|[\"'])|prisma"}},{"pattern":"db.$METHOD($$$)"}]}""",
            rule.Check.Rule);
    }

    [Theory]
    [InlineData("off", RuleMode.Off)]
    [InlineData("shadow", RuleMode.Shadow)]
    [InlineData("block", RuleMode.Block)]
    public void EveryMode_Loads(string text, RuleMode mode) =>
        Assert.Equal(mode, Parse(RuleYaml.With("mode: warn", "mode: " + text)).Value.Mode);

    [Fact]
    public void TheOtherOriginKinds_Load()
    {
        var rule = Parse(RuleYaml.With(
            "  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n",
            "  - kind: words\n    by: Ana Lima\n  - kind: imported\n    pack: acme-backend-rules\n    source_rule: no-console\n")).Value;

        Assert.Equal("Ana Lima", Assert.IsType<WordsOrigin>(rule.LearnedFrom[1]).By);
        Assert.Equal(new ImportedOrigin("acme-backend-rules", "no-console"), rule.LearnedFrom[2]);
    }

    [Fact]
    public void AFix_Loads_AsPlainText()
    {
        var rule = Parse(RuleYaml.With("  rule:\n", "  fix: \"orderRepository.$METHOD($$$)\"\n  rule:\n")).Value;

        Assert.Equal("orderRepository.$METHOD($$$)", rule.Fix);
    }

    // P3-2 / P3-1 (o): plain scalars keep their YAML type, quoted scalars are strings.
    [Fact]
    public void FR19_ScalarTypes_AreKeptInTheJsonTree()
    {
        var rule = Parse(RuleYaml.WithRule(
            """
            kind: call_expression
            nthChild:
              position: 1
              reverse: true
            regex: "1"
            has:
              pattern: '123'
              stopBy: end
            range:
              start: {line: 0, column: -2}
              end: {line: 1.5, column: 3e2}
            precedes:
              kind: null
            """)).Value;

        AssertJson(
            """{"kind":"call_expression","nthChild":{"position":1,"reverse":true},"regex":"1","has":{"pattern":"123","stopBy":"end"},"range":{"start":{"line":0,"column":-2},"end":{"line":1.5,"column":3e2}},"precedes":{"kind":null}}""",
            rule.Check.Rule);
    }

    [Fact]
    public void EveryRuleObjectKeyOfAstGrep_IsAccepted()
    {
        var rule = Parse(RuleYaml.WithRule(
            """
            all:
              - pattern: {context: "class A { $F }", selector: field_definition, strictness: relaxed}
              - not: {kind: comment}
              - inside: {kind: class_body, stopBy: {kind: program}, field: body}
              - follows: {regex: "^a"}
              - nthChild: {position: "2n+1", ofRule: {kind: identifier}}
            any:
              - nthChild: 3
              - nthChild: "2n"
            """));

        Assert.True(rule.IsSuccess, rule.IsSuccess ? null : rule.Error.Message);
    }

    [Theory]
    [InlineData("version: 1\n")]
    [InlineData("utils: {}\n")]
    [InlineData("sgconfig: ../sgconfig.yml\n")]
    public void FR19_AnUnknownTopLevelKey_IsNotLoaded(string line) =>
        AssertRefused(RuleYaml.Valid + line);

    [Theory]
    [InlineData("  rule:\n", "  customLanguages: {}\n  rule:\n")]
    [InlineData("  rule:\n", "  ruleDirs: [rules]\n  rule:\n")]
    [InlineData("  current_hits: 0\n", "  current_hits: 0\n  future: 1\n")]
    [InlineData("    commits: [a1b2c3d, e4f5a6b, 9c8d7e6]\n", "    commits: [a1b2c3d]\n    session: 0f3c2a9e\n")]
    public void FR19_AnUnknownNestedKey_IsNotLoaded(string oldText, string newText) =>
        AssertRefused(RuleYaml.With(oldText, newText));

    [Theory]
    [InlineData("mylang")]
    [InlineData("ts")]
    [InlineData("TypeScript")]
    [InlineData("./lang/custom.so")]
    public void FR19_ALanguageThatIsNotACanonicalBuiltIn_IsNotLoaded(string language) =>
        AssertRefused(RuleYaml.With("language: typescript", "language: " + language));

    [Theory]
    [InlineData("semgrep")]
    [InlineData("AST-GREP")]
    public void FR19_AnEngineOtherThanAstGrep_IsNotLoaded(string engine) =>
        AssertRefused(RuleYaml.With("engine: ast-grep", "engine: " + engine));

    [Theory]
    [InlineData("matches: my-util\n")]
    [InlineData("utils: {a: {kind: x}}\n")]
    [InlineData("transform: {}\n")]
    [InlineData("rewriters: []\n")]
    [InlineData("constraints: {}\n")]
    [InlineData("kind: x\nhas:\n  matches: util\n")]
    [InlineData("kind: x\nnot:\n  command: rm\n")]
    [InlineData("all:\n  - kind: x\n  - {url: \"https://example.com\"}\n")]
    [InlineData("pattern: {context: a, file: x.ts}\n")]
    [InlineData("range: {start: {line: 1, column: 1, file: x}, end: {line: 1, column: 2}}\n")]
    [InlineData("nthChild: {position: 1, of: x}\n")]
    public void FR19_ARuleObjectKeyOutsideAstGrepsRuleObject_IsNotLoaded(string rule) =>
        AssertRefused(RuleYaml.WithRule(rule));

    [Theory]
    [InlineData("- kind: x\n")]
    [InlineData("any: {kind: x}\n")]
    [InlineData("not: [kind]\n")]
    [InlineData("kind: {a: b}\n")]
    [InlineData("has: x\n")]
    [InlineData("? [a]\n: b\n")]
    public void FR19_ARuleObjectOfTheWrongShape_IsNotLoaded(string rule) =>
        AssertRefused(RuleYaml.WithRule(rule));

    [Theory]
    [InlineData("kind: .inf\n")]
    [InlineData("kind: -.Inf\n")]
    [InlineData("kind: .nan\n")]
    [InlineData("nthChild: 99999999999999999999\n")]
    public void FR19_ANumberJsonCannotHold_IsNotLoaded(string rule) =>
        AssertRefused(RuleYaml.WithRule(rule));

    [Theory]
    [InlineData("id: db-via-repository\n", "")]
    [InlineData("summary: Route files must not call the database directly; use the repository layer.\n", "")]
    [InlineData("rationale: Keeps queries in one place so they can be tested and changed without touching routes.\n", "")]
    [InlineData("mode: warn\n", "")]
    [InlineData("backtest:\n  past_catches: 7\n  current_hits: 0\n", "")]
    [InlineData("  past_catches: 7\n", "")]
    [InlineData("  engine: ast-grep\n", "")]
    [InlineData("  language: typescript\n", "")]
    [InlineData("  files: [\"src/routes/**/*.ts\"]\n", "")]
    public void FR19_AMissingRequiredField_IsNotLoaded(string oldText, string newText) =>
        AssertRefused(RuleYaml.With(oldText, newText));

    // R-SEC-7: without both approval fields the rule is not loaded.
    [Theory]
    [InlineData("approved_by: you\n")]
    [InlineData("approved_at: 2026-11-25\n")]
    public void FR19_ARuleWithoutItsApproval_IsNotLoaded(string line)
    {
        var error = AssertRefused(RuleYaml.With(line, string.Empty));

        Assert.Contains("approv", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_AnIdThatIsNotTheFileName_IsNotLoaded() =>
        AssertRefused(RuleYaml.With("id: db-via-repository", "id: other-rule"));

    [Theory]
    [InlineData("mode: enforce")]
    [InlineData("mode: Warn")]
    [InlineData("approved_at: 2026-13-01")]
    [InlineData("approved_at: 25/11/2026")]
    [InlineData("approved_at: 2026-11-25T10:00:00Z")]
    [InlineData("  past_catches: -1")]
    [InlineData("  past_catches: 1000001")]
    [InlineData("  past_catches: \"7\"")]
    [InlineData("  past_catches: 7.5")]
    [InlineData("  past_catches: [7]")]
    public void FR19_AValueOutsideItsFormat_IsNotLoaded(string line)
    {
        var key = line[..(line.IndexOf(':', StringComparison.Ordinal) + 1)];
        var old = RuleYaml.Valid.Split('\n').Single(existing => existing.StartsWith(key, StringComparison.Ordinal));
        AssertRefused(RuleYaml.With(old + "\n", line + "\n"));
    }

    [Fact]
    public void BacktestAtItsLimit_Loads() =>
        Assert.Equal(1_000_000, Parse(RuleYaml.With("  past_catches: 7", "  past_catches: 1000000")).Value.Backtest.PastCatches);

    [Theory]
    [InlineData("summary", 200)]
    [InlineData("rationale", 1_000)]
    [InlineData("message", 500)]
    [InlineData("approved_by", 200)]
    public void FR19_ATextField_IsLimited(string field, int limit)
    {
        Assert.True(Parse(WithText(field, new string('x', limit))).IsSuccess);
        AssertRefused(WithText(field, new string('x', limit + 1)));
    }

    [Fact]
    public void FR19_AFix_IsLimitedTo2000Characters()
    {
        Assert.True(Parse(RuleYaml.With("  rule:\n", $"  fix: {new string('x', 2_000)}\n  rule:\n")).IsSuccess);
        AssertRefused(RuleYaml.With("  rule:\n", $"  fix: {new string('x', 2_001)}\n  rule:\n"));
    }

    [Theory]
    [InlineData("summary", "\"\"")]
    [InlineData("summary", "\"two\\nlines\"")]
    [InlineData("summary", "\"a\\u2028b\"")]
    [InlineData("summary", "\"a\\tb\"")]
    [InlineData("approved_by", "\"you\\nand me\"")]
    [InlineData("rationale", "\"bell\\a\"")]
    [InlineData("message", "\"escape \\e[2J\"")]
    [InlineData("message", "\"\"")]
    public void FR19_AControlCharacterOrAnEmptyText_IsNotLoaded(string field, string value) =>
        AssertRefused(WithText(field, value));

    [Theory]
    [InlineData("rationale", "\"line one\\nline two\\twith a tab\"")]
    [InlineData("message", "\"line one\\nline two\"")]
    public void ALineFeedOrTab_IsAllowedInLongText(string field, string value) =>
        Assert.True(Parse(WithText(field, value)).IsSuccess);

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"/etc/**\"]")]
    [InlineData("[\"C:/x/*.ts\"]")]
    [InlineData("[\"c:x.ts\"]")]
    [InlineData("[\"src\\\\x.ts\"]")]
    [InlineData("[\"../outside/*.ts\"]")]
    [InlineData("[\"src/../../x.ts\"]")]
    [InlineData("[\"src/..\"]")]
    [InlineData("[\"\"]")]
    [InlineData("[\"a\\u0000b\"]")]
    [InlineData("[{a: b}]")]
    [InlineData("\"src/**\"")]
    public void FR19_AGlobThatIsNotRepoRelative_IsNotLoaded(string files) =>
        AssertRefused(RuleYaml.With("files: [\"src/routes/**/*.ts\"]", "files: " + files));

    [Fact]
    public void FR19_Globs_AreLimitedInCountAndLength()
    {
        Assert.True(Parse(WithFiles(Enumerable.Repeat("src/*.ts", 50))).IsSuccess);
        AssertRefused(WithFiles(Enumerable.Repeat("src/*.ts", 51)));
        Assert.True(Parse(WithFiles(["src/" + new string('a', 252)])).IsSuccess);
        AssertRefused(WithFiles(["src/" + new string('a', 253)]));
    }

    [Theory]
    [InlineData("[A1B2C3D]")]
    [InlineData("[a1b2c3]")]
    [InlineData("[]")]
    [InlineData("[\"a1b2c3d; rm -rf\"]")]
    [InlineData("a1b2c3d")]
    public void FR19_ACommitIdOutsideItsFormat_IsNotLoaded(string commits) =>
        AssertRefused(RuleYaml.With("commits: [a1b2c3d, e4f5a6b, 9c8d7e6]", "commits: " + commits));

    [Theory]
    [InlineData("claude-code/2026-11-20T10:12")]
    [InlineData("ABCDEF12")]
    [InlineData("abc")]
    public void FR19_ASessionOutsideTheSessionIdFormat_IsNotLoaded(string session) =>
        AssertRefused(RuleYaml.With("session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20", "session: " + session));

    [Theory]
    [InlineData("  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n", "  - kind: review\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n")]
    [InlineData("  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n", "  - kind: imported\n    pack: ../x\n    source_rule: a\n")]
    [InlineData("  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n", "  - kind: imported\n    pack: acme\n    source_rule: \"2024\"\n")]
    [InlineData("  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n", "  - kind: words\n    by: \"a\\nb\"\n")]
    [InlineData("  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n", "  - kind: chat\n")]
    [InlineData("  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n", "  - session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n")]
    public void FR19_ALearnedFromEntryOutsideItsFormat_IsNotLoaded(string oldText, string newText) =>
        AssertRefused(RuleYaml.With(oldText, newText));

    [Fact]
    public void FR19_LearnedFrom_HoldsOneToOneHundredEntries()
    {
        var entry = "  - kind: words\n    by: you\n";
        var start = RuleYaml.Valid.IndexOf("  - kind: silent_git", StringComparison.Ordinal);
        var end = RuleYaml.Valid.IndexOf("backtest:", StringComparison.Ordinal);
        string With(int count) => RuleYaml.Valid[..start] + string.Concat(Enumerable.Repeat(entry, count)) + RuleYaml.Valid[end..];

        Assert.True(Parse(With(100)).IsSuccess);
        AssertRefused(With(101));
        AssertRefused(RuleYaml.Valid[..start].Replace("learned_from:\n", "learned_from: []\n", StringComparison.Ordinal) + RuleYaml.Valid[end..]);
    }

    [Fact]
    public void FR19_Commits_HoldAtMostOneHundredIds()
    {
        AssertRefused(RuleYaml.With(
            "commits: [a1b2c3d, e4f5a6b, 9c8d7e6]",
            "commits: [" + string.Join(", ", Enumerable.Repeat("a1b2c3d", 101)) + "]"));
    }

    // An alias can multiply a small file into a huge tree; tags can ask a parser to build a type (DECISIONS P3-1 o).
    [Theory]
    [InlineData("summary: Route files must not call the database directly; use the repository layer.", "summary: &s Route files")]
    [InlineData("approved_by: you", "approved_by: !!str you")]
    [InlineData("approved_by: you", "approved_by: !custom you")]
    public void FR19_AnAnchorAliasOrTag_IsNotLoaded(string oldText, string newText) =>
        AssertRefused(RuleYaml.With(oldText, newText));

    [Fact]
    public void FR19_AnAlias_IsNotLoaded() =>
        AssertRefused(RuleYaml.WithRule("all:\n  - &a {kind: x}\n  - *a\n"));

    [Fact]
    public void FR19_NestingDeeperThan32Levels_IsNotLoaded()
    {
        // The root mapping, check and rule are levels 1 to 3; each `not` adds one, and the innermost {kind: x} one more.
        string Nested(int depth) => string.Concat(Enumerable.Repeat("{not: ", depth)) + "{kind: x}" + new string('}', depth);

        Assert.True(Parse(RuleYaml.WithRule("not: " + Nested(28))).IsSuccess);
        AssertRefused(RuleYaml.WithRule("not: " + Nested(29)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("- a\n- b\n")]
    [InlineData("just text\n")]
    [InlineData("id: [unclosed\n")]
    public void FR19_AFileThatIsNotOneMapping_IsNotLoaded(string text) => AssertRefused(text);

    [Fact]
    public void FR19_TwoDocuments_AreNotLoaded() => AssertRefused(RuleYaml.Valid + "---\n" + RuleYaml.Valid);

    [Fact]
    public void FR19_ADuplicateKey_IsNotLoaded() => AssertRefused(RuleYaml.Valid + "mode: block\n");

    // DECISIONS P3-1 (p): format characters (bidi overrides, zero-width), lone surrogates and private-use characters
    // could hide text from a reviewer or the model; they are refused in every text field.
    [Theory]
    [InlineData("summary", "\"a\\u202Eb\"")]
    [InlineData("summary", "\"a\\u200Bb\"")]
    [InlineData("summary", "\"a\\u2066b\\u2069\"")]
    [InlineData("approved_by", "\"you\\uFEFF\"")]
    [InlineData("rationale", "\"a\\u202Db\"")]
    [InlineData("rationale", "\"a\\uE000b\"")]
    [InlineData("message", "\"lone \\uD800 surrogate\"")]
    [InlineData("message", "\"a\\u2067b\"")]
    public void FR19_AFormatSurrogateOrPrivateUseCharacter_IsNotLoaded(string field, string value) =>
        AssertRefused(WithText(field, value));

    [Theory]
    [InlineData("  fix: \"a\\u200Db\"\n")]
    [InlineData("  fix: \"\\uDC00\"\n")]
    public void FR19_AFixWithAFormatOrSurrogateCharacter_IsNotLoaded(string fix) =>
        AssertRefused(RuleYaml.With("  rule:\n", fix + "  rule:\n"));

    [Fact]
    public void FR19_AWordsAuthorWithABidiOverride_IsNotLoaded() =>
        AssertRefused(RuleYaml.With(
            "  - kind: chat\n    session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20\n",
            "  - kind: words\n    by: \"you\\u202E\"\n"));

    // DECISIONS P3-1 (p): a text field must be a string; a plain null, boolean or number is refused.
    [Theory]
    [InlineData("summary", "null")]
    [InlineData("summary", "~")]
    [InlineData("summary", "true")]
    [InlineData("approved_by", "2026")]
    [InlineData("rationale", "1.5")]
    [InlineData("message", "12")]
    public void FR19_APlainNonStringScalarInATextField_IsNotLoaded(string field, string value) =>
        AssertRefused(WithText(field, value));

    [Theory]
    [InlineData("summary", "\"null\"", "null")]
    [InlineData("approved_by", "'2026'", "2026")]
    [InlineData("message", "\"true\"", "true")]
    public void AQuotedTextThatReadsLikeAnotherType_Loads(string field, string value, string expected)
    {
        var rule = Parse(WithText(field, value)).Value;

        Assert.Equal(expected, field switch { "summary" => rule.Summary, "approved_by" => rule.ApprovedBy, _ => rule.Message });
    }

    [Theory]
    [InlineData("<<: {mode: block}\n")]
    [InlineData("<<: [{mode: block}]\n")]
    public void FR19_AMergeKeyAtTheTop_IsNotLoaded(string line) => AssertRefused(RuleYaml.Valid + line);

    [Fact]
    public void FR19_AMergeKeyInTheRuleObject_IsNotLoaded() =>
        AssertRefused(RuleYaml.WithRule("kind: x\n<<: {regex: a}\n"));

    [Fact]
    public void FR19_AnExplicitSecondDocument_IsNotLoaded() =>
        AssertRefused("---\n" + RuleYaml.Valid + "...\n---\nid: other\n");

    [Fact]
    public void CrlfLineEndings_LoadTheSameRule()
    {
        var lf = Parse(RuleYaml.Valid).Value;

        var crlf = Parse(RuleYaml.Valid.Replace("\n", "\r\n", StringComparison.Ordinal)).Value;

        Assert.True(RuleFileComparison.Same(lf, crlf));
    }

    // DECISIONS P3-1 (p): a leading byte order mark (some Windows editors add one) is dropped.
    [Fact]
    public void ALeadingByteOrderMark_IsDropped()
    {
        var rule = Parse("\uFEFF" + RuleYaml.Valid).Value;

        Assert.Equal(RuleYaml.Id, rule.Id);
    }

    [Fact]
    public void FR19_AByteOrderMarkInsideTheText_IsNotLoaded() =>
        AssertRefused(RuleYaml.With("approved_by: you", "approved_by: \"y\\uFEFFou\""));

    // R-ERR-5: a refused value is never echoed, wherever it is.
    [Theory]
    [InlineData("approved_by: you", "approved_by: " + Secret + "\napi_key: " + Secret)]
    [InlineData("language: typescript", "language: " + Secret)]
    [InlineData("  rule:\n", "  " + Secret + ": 1\n  rule:\n")]
    [InlineData("commits: [a1b2c3d, e4f5a6b, 9c8d7e6]", "commits: [" + Secret + "]")]
    [InlineData("files: [\"src/routes/**/*.ts\"]", "files: [\"../" + Secret + "\"]")]
    [InlineData("id: db-via-repository", "id: " + Secret)]
    public void FR19_AnErrorNeverEchoesAValue(string oldText, string newText)
    {
        var error = AssertRefused(RuleYaml.With(oldText, newText));

        Assert.DoesNotContain("SECRETVALUE", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_ARuleObjectKeyIsNeverEchoed()
    {
        var error = AssertRefused(RuleYaml.WithRule("kind: x\n" + Secret + ": 1\n"));

        Assert.DoesNotContain("SECRETVALUE", error.Message, StringComparison.Ordinal);
    }

    private static Result<RuleFile> Parse(string text) => RuleFileParser.Parse(text, RuleYaml.Id);

    private static Error AssertRefused(string text)
    {
        var result = Parse(text);
        Assert.False(result.IsSuccess, "The rule file loaded, but it should have been refused.");
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains($".tenet/rules/{RuleYaml.Id}.yml", result.Error.Message, StringComparison.Ordinal);
        return result.Error;
    }

    private static string WithText(string field, string value)
    {
        var old = RuleYaml.Valid.Split('\n').First(line => line.StartsWith(field + ":", StringComparison.Ordinal));
        if (field == "message")
        {
            var start = RuleYaml.Valid.IndexOf("message:", StringComparison.Ordinal);
            return RuleYaml.Valid[..start] + "message: " + value + "\n";
        }

        return RuleYaml.With(old + "\n", $"{field}: {value}\n");
    }

    private static string WithFiles(IEnumerable<string> files) =>
        RuleYaml.With("files: [\"src/routes/**/*.ts\"]", "files: [" + string.Join(", ", files.Select(file => $"\"{file}\"")) + "]");

    // Compared as trees: kinds must match (a number is not a string), and the writer may escape characters differently.
    internal static void AssertJson(string expected, JsonElement actual)
    {
        using var document = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(document.RootElement, actual), actual.GetRawText());
    }
}

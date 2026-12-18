using System.Text;
using System.Text.Json;
using Tenet.Checks.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.AstGrep;

// SPEC.md §7.19 and FR-24: the fix applier asks ast-grep for each hit's concrete replacement and byte range and computes
// the new text itself (ast-grep's own update mode is never used), on a snippet on standard input, with Tenet's own config.
public sealed class AstGrepFixApplierTests
{
    private const int SixteenMiB = 16 * 1024 * 1024;
    private static readonly AstGrepPaths Paths = new(Path.GetFullPath("tenet-bin/ast-grep"), Path.GetFullPath("tenet-bin/sgconfig.yml"));
    private static readonly RuleCheck Rule = PinnedAstGrep.Rule("no-db", """{"pattern": "db.query($A)"}""", language: "javascript");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // DECISIONS P3-2 (d): one line of JSON; the fix is one more JSON string, so its line breaks and "---" stay inside it
    // and cannot add a key or start another rule. Standard input, Tenet's config, no --update-all, 16 MiB of output.
    [Fact]
    public async Task FR24_TheFixIsPassedAsOneJsonStringBesideTheRule_OnStandardInput()
    {
        var runner = new ScriptedRunner(_ => Output(0, string.Empty));
        const string hostile = "repo.find($A)\n---\nid: other\nseverity: error";

        await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, hostile, "db.query(1);\n", Token);

        var request = Assert.Single(runner.Requests);
        Assert.Equal(Paths.Binary, request.FileName);
        var inline = request.Arguments[4];
        Assert.Equal(["scan", "--config", Paths.Config, "--inline-rules", inline, "--json=stream", "--stdin"], request.Arguments);
        Assert.DoesNotContain('\n', inline);
        using var rule = JsonDocument.Parse(inline);
        Assert.Equal(["id", "language", "files", "rule", "fix"], rule.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal(hostile, rule.RootElement.GetProperty("fix").GetString());
        Assert.Equal(Encoding.UTF8.GetBytes("db.query(1);\n"), request.StandardInput);
        Assert.Equal(SixteenMiB, request.MaxOutputBytes);
        Assert.Null(request.WorkingDirectory);
    }

    [Fact]
    public async Task FR24_EveryReplacement_IsSplicedIn_ByByteRange()
    {
        // "é" is two bytes in UTF-8: the ranges are byte offsets, not character offsets.
        const string snippet = "é = db.query(1);\nx(db.query(2));\n";
        var runner = new ScriptedRunner(_ => Output(0, Replacement(5, 16, "repo.find(1)") + "\n" + Replacement(20, 31, "repo.find(2)") + "\n"));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "repo.find($A)", snippet, Token);

        Assert.Equal("é = repo.find(1);\nx(repo.find(2));\n", fixedText.Value);
    }

    // SPEC.md §7.19 step 5 (DECISIONS W4-f T4.15-4): tenet fix asks for the replacements themselves, each with its byte
    // range, in ast-grep's order, and splices only the selected ones; the same run and checks as the snippet fix.
    [Fact]
    public async Task FR24_FindReplacements_GivesEachReplacementWithItsByteRange()
    {
        const string snippet = "é = db.query(1);\nx(db.query(2));\n";
        var runner = new ScriptedRunner(_ => Output(0, Replacement(20, 31, "repo.find(2)") + "\n" + Replacement(5, 16, "repo.find(1)") + "\n"));

        var found = await new AstGrepFixApplier(runner, Paths).FindReplacementsAsync(Rule, "repo.find($A)", snippet, Token);

        Assert.Equal([new FixReplacement(20, 31, "repo.find(2)"), new FixReplacement(5, 16, "repo.find(1)")], found.Value);
        Assert.Equal("--stdin", Assert.Single(runner.Requests).Arguments[^1]);
    }

    [Fact]
    public async Task FR24_FindReplacements_RefusesARangeOutsideTheSnippet()
    {
        var runner = new ScriptedRunner(_ => Output(0, Replacement(0, 99, "x") + "\n"));

        var found = await new AstGrepFixApplier(runner, Paths).FindReplacementsAsync(Rule, "repo.find($A)", "db.query(1);\n", Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, found.Error.Code);
    }

    [Fact]
    public async Task FR24_NoHit_GivesTheSnippetBackUnchanged()
    {
        var runner = new ScriptedRunner(_ => Output(0, string.Empty));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "repo.find($A)", "ok();\n", Token);

        Assert.Equal("ok();\n", fixedText.Value);
    }

    // A match inside another match: only the outer one is replaced, as its replacement already holds the inner code.
    [Fact]
    public async Task FR24_AReplacementInsideAnEarlierOne_IsLeftOut()
    {
        var runner = new ScriptedRunner(_ => Output(0, Replacement(4, 10, "bar(1)") + "\n" + Replacement(0, 11, "bar(foo(1))") + "\n"));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "bar($A)", "foo(foo(1));\n", Token);

        Assert.Equal("bar(foo(1));\n", fixedText.Value);
    }

    // Two matches that start at the same byte (a call chain and its first call): the longer, outer one is replaced, as its
    // replacement already holds the inner code, whatever order ast-grep gives them in.
    [Fact]
    public async Task FR24_OfTwoReplacementsStartingTogether_TheOuterOneIsMade()
    {
        var runner = new ScriptedRunner(_ => Output(0, Replacement(0, 6, "baz(1)") + "\n" + Replacement(0, 10, "bar(1).y()") + "\n"));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "x", "foo(1).x();\n", Token);

        Assert.Equal("bar(1).y();\n", fixedText.Value);
    }

    // R-PAT-2: output that is not a replacement inside the snippet cannot be trusted.
    [Theory]
    [InlineData(-1, 3)]
    [InlineData(2, 1)]
    [InlineData(0, 99)]
    [InlineData(1, 2)]
    public async Task FR24_AReplacementOutsideTheSnippet_OrInsideACharacter_IsCheckEngineFailed(int start, int end)
    {
        var runner = new ScriptedRunner(_ => Output(0, Replacement(start, end, "x") + "\n"));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "x", "é;\n", Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, fixedText.Error.Code);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"ruleId":"no-db","range":{"byteOffset":{"start":0,"end":1}}}""")]
    [InlineData("""{"ruleId":"other","replacement":"x","replacementOffsets":{"start":0,"end":1}}""")]
    public async Task FR24_AnOutputLineThatIsNotAReplacementOfTheRule_IsCheckEngineFailed(string line)
    {
        var runner = new ScriptedRunner(_ => Output(0, line + "\n"));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "x", "abc;\n", Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, fixedText.Error.Code);
    }

    [Fact]
    public async Task FR24_ExitEight_IsRuleInvalid_AndAnyOtherFailure_IsCheckEngineFailed()
    {
        var rejected = await new AstGrepFixApplier(new ScriptedRunner(_ => Output(8, string.Empty, "Error: Cannot parse rule")), Paths)
            .ApplyToSnippetAsync(Rule, "x", "abc;\n", Token);
        var failed = await new AstGrepFixApplier(new ScriptedRunner(_ => Output(2, string.Empty, "boom")), Paths)
            .ApplyToSnippetAsync(Rule, "x", "abc;\n", Token);
        var errorLine = await new AstGrepFixApplier(new ScriptedRunner(_ => Output(0, string.Empty, "ERROR: oops")), Paths)
            .ApplyToSnippetAsync(Rule, "x", "abc;\n", Token);
        var timeout = await new AstGrepFixApplier(new ScriptedRunner(_ => Result<ProcessOutput>.Failure(new Error(ErrorCode.Timeout, "t"))), Paths)
            .ApplyToSnippetAsync(Rule, "x", "abc;\n", Token);

        Assert.Equal(
            [ErrorCode.RuleInvalid, ErrorCode.CheckEngineFailed, ErrorCode.CheckEngineFailed, ErrorCode.Timeout],
            new[] { rejected, failed, errorLine, timeout }.Select(result => result.Error.Code));
    }

    // R-SEC-16, DECISIONS P3-2 (c): a snippet is at most 1 MiB; a larger one never reaches ast-grep.
    [Fact]
    public async Task FR24_ASnippetOverOneMebibyte_IsRefused_WithoutStartingAstGrep()
    {
        var runner = new ScriptedRunner(_ => Output(0, string.Empty));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "x", new string('a', (1024 * 1024) + 1), Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, fixedText.Error.Code);
        Assert.Empty(runner.Requests);
    }

    // DECISIONS P3-2 (h): the rule and its fix are one argument, and the whole command line must fit 24,000 characters.
    // A fix within C4's 2,000 characters, of a character JSON writes as six ("\u0001") and Windows quoting adds a seventh
    // to, beside a rule pattern of the same, is over the budget: RuleInvalid, and ast-grep is never started.
    [Fact]
    public async Task FR24_ARuleAndFixOverTheCommandLineBudget_IsRuleInvalid_WithoutStartingAstGrep()
    {
        var runner = new ScriptedRunner(_ => Output(0, string.Empty));
        var rule = PinnedAstGrep.Rule("no-db", "{\"pattern\": \"" + string.Concat(Enumerable.Repeat("\\u0001", 2_000)) + "\"}", language: "javascript");

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(rule, new string('\u0001', 2_000), "db.query(1);\n", Token);

        Assert.Equal(ErrorCode.RuleInvalid, fixedText.Error.Code);
        Assert.Empty(runner.Requests);
    }

    // A snippet that is not valid UTF-16 (a lone surrogate) cannot be written as UTF-8: a failure that shows no code, not
    // an exception.
    [Fact]
    public async Task FR24_ASnippetWithALoneSurrogate_IsCheckEngineFailed_WithoutStartingAstGrep()
    {
        var runner = new ScriptedRunner(_ => Output(0, string.Empty));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "x", "SECRET-CODE\ud800;\n", Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, fixedText.Error.Code);
        Assert.DoesNotContain("SECRET-CODE", fixedText.Error.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    // Two hits that insert at the same place (the same empty range) are one replacement, made once.
    [Fact]
    public async Task FR24_TwoIdenticalEmptyRanges_AreInsertedOnce()
    {
        var runner = new ScriptedRunner(_ => Output(0, Replacement(0, 0, "use();") + "\n" + Replacement(0, 0, "use();") + "\n"));

        var fixedText = await new AstGrepFixApplier(runner, Paths).ApplyToSnippetAsync(Rule, "use();", "abc;\n", Token);

        Assert.Equal("use();abc;\n", fixedText.Value);
    }

    // The real pinned ast-grep (R-TEST-6): two hits fixed, a nested hit left to the outer replacement, an undefined meta
    // variable in the fix rejected.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR24_WithTheRealEngine_TheFixGivesTheExpectedText()
    {
        var applier = new AstGrepFixApplier(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);

        var fixedText = await applier.ApplyToSnippetAsync(Rule, "repo.find($A)", "const é = db.query(1);\nfoo(db.query(2))\n", Token);
        var nested = await applier.ApplyToSnippetAsync(
            PinnedAstGrep.Rule("foo", """{"pattern": "foo($A)"}""", language: "javascript"), "bar($A)", "foo(foo(1));\n", Token);
        var rejected = await applier.ApplyToSnippetAsync(Rule, "repo.find($B)", "db.query(1);\n", Token);

        Assert.Equal("const é = repo.find(1);\nfoo(repo.find(2))\n", fixedText.Value);
        Assert.Equal("bar(foo(1));\n", nested.Value);
        Assert.Equal(ErrorCode.RuleInvalid, rejected.Error.Code);
    }

    // The fix is written by Utf8JsonWriter, which escapes non-ASCII as \uXXXX and a character outside the BMP as a
    // surrogate pair (😀); the real pinned ast-grep must read that back as the one character.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR24_WithTheRealEngine_AFixWithNonAsciiAndANonBmpCharacter_IsAppliedAsWritten()
    {
        var applier = new AstGrepFixApplier(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);

        var fixedText = await applier.ApplyToSnippetAsync(Rule, "repo.find($A, \"é😀\")", "const é = db.query(1);\n", Token);

        Assert.Equal("const é = repo.find(1, \"é😀\");\n", fixedText.Value);
    }

    // SPEC.md §7.19 step 2, "parse with no error nodes": the fix validation runs Tenet's own rule `kind: ERROR` in the
    // rule's language through the engine; with the pinned ast-grep it hits broken code and not sound code.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR24_WithTheRealEngine_AKindErrorRule_HitsCodeThatDoesNotParse()
    {
        var engine = new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);
        var parseCheck = PinnedAstGrep.Rule("tenet-parse-error", """{"kind": "ERROR"}""", ["**"]);

        var broken = await engine.RunOnSnippetAsync([parseCheck], "const a = (;\n", Token);
        var sound = await engine.RunOnSnippetAsync([parseCheck], "const a = orders.list(1);\n", Token);

        Assert.NotEmpty(broken.Value);
        Assert.Empty(sound.Value);
    }

    private static string Replacement(int start, int end, string replacement) =>
        $$$"""{"text":"t","range":{"byteOffset":{"start":{{{start}}},"end":{{{end}}}},"start":{"line":0,"column":0},"end":{"line":0,"column":1}},"file":"STDIN","replacement":"{{{replacement}}}","replacementOffsets":{"start":{{{start}}},"end":{{{end}}}},"ruleId":"no-db"}""";

    private static Result<ProcessOutput> Output(int exitCode, string standardOutput, string standardError = "") =>
        Result<ProcessOutput>.Success(new ProcessOutput(exitCode, standardOutput, standardError));

    private sealed class ScriptedRunner(Func<ProcessRequest, Result<ProcessOutput>> answer) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }
}

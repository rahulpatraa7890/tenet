using System.Text;
using System.Text.Json;
using Tenet.Checks.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.AstGrep;

/// <summary>How the engine calls ast-grep and reads its answer, on a scripted process runner (SPEC.md §7.8; DECISIONS P3-2).</summary>
public sealed class AstGrepCheckEngineTests
{
    private const int SixteenMiB = 16 * 1024 * 1024;
    private const int OneMiB = 1024 * 1024;
    private static readonly AstGrepPaths Paths = new(Path.GetFullPath("tenet-bin/ast-grep"), Path.GetFullPath("tenet-bin/sgconfig.yml"));
    private static readonly string RepoRoot = Path.GetFullPath("repo");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Name_IsAstGrep()
    {
        Assert.Equal("ast-grep", new AstGrepCheckEngine(new ScriptedRunner(), Paths).Name);
    }

    // R-PERF-3, R-AOT-5, R-SEC-16: one process for all rules and files, an argument list, Tenet's own config, the
    // repository root as working directory, paths after "--", and the 16 MiB output limit.
    [Fact]
    public async Task Run_StartsAstGrepOnceWithAllRulesAndFiles()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        await engine.RunAsync([Rule("a"), Rule("b")], RepoRoot, ["src/a.ts", "lib/b.ts"], Token);

        var request = Assert.Single(runner.Requests);
        Assert.Equal(Paths.Binary, request.FileName);
        Assert.Equal(
            ["scan", "--config", Paths.Config, "--inline-rules", InlineRules(request), "--json=stream", "--", "src/a.ts", "lib/b.ts"],
            request.Arguments);
        Assert.Equal(RepoRoot, request.WorkingDirectory);
        Assert.Equal(SixteenMiB, request.MaxOutputBytes);
        Assert.Null(request.StandardInput);
    }

    [Fact]
    public async Task Snippet_IsPassedOnStandardInput()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        await engine.RunOnSnippetAsync([Rule("a")], "console.log(\"é\");\n", Token);

        var request = Assert.Single(runner.Requests);
        Assert.Equal(["scan", "--config", Paths.Config, "--inline-rules", InlineRules(request), "--json=stream", "--stdin"], request.Arguments);
        Assert.Equal(Encoding.UTF8.GetBytes("console.log(\"é\");\n"), request.StandardInput);
        Assert.Equal(SixteenMiB, request.MaxOutputBytes);
    }

    [Fact]
    public async Task Validate_RunsTheOneRuleOnAnEmptySnippet()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.ValidateAsync(Rule("a"), Token);

        Assert.True(result.IsSuccess);
        var request = Assert.Single(runner.Requests);
        Assert.Equal("--stdin", request.Arguments[^1]);
        Assert.Empty(request.StandardInput!);
        Assert.Single(InlineRules(request).Split('\n'));
    }

    // DECISIONS P3-2 (d): each rule is one line of JSON with only id, language, files and rule, separated by "---".
    [Fact]
    public async Task FR19_EachRuleIsOneLineOfJson_WithOnlyTenetsKeys()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);
        var hostile = new RuleCheck(
            "x\n---\nid: evil\nseverity: error",
            "typescript\n---\n",
            ["src/**\n---\n"],
            Json("""{"pattern": "a\n---\nb", "severity": "error", "utils": {}}"""));

        await engine.RunAsync([hostile, Rule("plain")], RepoRoot, ["a.ts"], Token);

        var lines = InlineRules(Assert.Single(runner.Requests)).Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal("---", lines[1]);
        foreach (var line in new[] { lines[0], lines[2] })
        {
            using var document = JsonDocument.Parse(line);
            Assert.Equal(
                ["files", "id", "language", "rule"],
                document.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        }

        using var first = JsonDocument.Parse(lines[0]);
        Assert.Equal(hostile.RuleId, first.RootElement.GetProperty("id").GetString());
        Assert.Equal(hostile.Language, first.RootElement.GetProperty("language").GetString());
        Assert.Equal("src/**\n---\n", first.RootElement.GetProperty("files")[0].GetString());
        Assert.Equal("error", first.RootElement.GetProperty("rule").GetProperty("severity").GetString());
    }

    // The rule object is passed unchanged, scalar types included (nthChild takes a number).
    [Fact]
    public async Task TheRuleObject_IsPassedUnchanged()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);
        var rule = Json("""{"kind": "argument", "nthChild": 1, "not": {"regex": "^x$"}, "any": [{"pattern": "a"}, {"pattern": "b"}]}""");

        await engine.RunAsync([new RuleCheck("r", "typescript", ["**/*.ts"], rule)], RepoRoot, ["a.ts"], Token);

        using var written = JsonDocument.Parse(InlineRules(Assert.Single(runner.Requests)));
        Assert.Equal(rule.GetRawText().Replace(" ", string.Empty, StringComparison.Ordinal), written.RootElement.GetProperty("rule").GetRawText());
    }

    // SPEC.md §7.8 step 2; DECISIONS T4.3-6: a rule's fix is written as "fix" only when the rule carries one.
    [Fact]
    public async Task FR24_ARuleWithAFix_IsWrittenWithIt_AndARuleWithoutOne_IsNot()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        await engine.RunAsync([Rule("a") with { Fix = "logger.info($$$A)" }, Rule("b")], RepoRoot, ["a.ts"], Token);

        var lines = InlineRules(Assert.Single(runner.Requests)).Split("\n---\n");
        using var withFix = JsonDocument.Parse(lines[0]);
        using var withoutFix = JsonDocument.Parse(lines[1]);
        Assert.Equal("logger.info($$$A)", withFix.RootElement.GetProperty("fix").GetString());
        Assert.False(withoutFix.RootElement.TryGetProperty("fix", out _));
    }

    // SPEC.md §1, R-PAT-2: the adapter turns 0-based lines into 1-based ones; the result is sorted by file, line, rule.
    [Fact]
    public async Task FR10_HitsAreReadFromTheJsonStream_AndSorted()
    {
        var runner = new ScriptedRunner(Output(
            0,
            HitLine("b", "src/routes/a.ts", 41) + "\n" + HitLine("a", "src/routes/a.ts", 41) + "\n" + HitLine("a", "lib/b.ts", 3) + "\n"));
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a"), Rule("b")], RepoRoot, ["src/routes/a.ts", "lib/b.ts"], Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [new Hit("a", "lib/b.ts", 4), new Hit("a", "src/routes/a.ts", 42), new Hit("b", "src/routes/a.ts", 42)],
            result.Value);
    }

    // DECISIONS P3-2 (i): a hit must be on a file that was asked for.
    [Fact]
    public async Task AHitOnAFileThatWasNotRequested_IsCheckEngineFailed()
    {
        var engine = new AstGrepCheckEngine(new ScriptedRunner(Output(0, HitLine("a", "other.ts", 0) + "\n")), Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    // R-SEC-9, DECISIONS P3-2 (i): a path that could leave the repository root, or is not canonical, never reaches ast-grep.
    [Theory]
    [InlineData("")]
    [InlineData("../a.ts")]
    [InlineData("src/../../a.ts")]
    [InlineData("src\\..\\a.ts")]
    [InlineData("src/..")]
    [InlineData("./a.ts")]
    [InlineData("src/./a.ts")]
    [InlineData("src//a.ts")]
    [InlineData("src/")]
    [InlineData("/etc/passwd")]
    [InlineData("\\a.ts")]
    public async Task FR19_ANonCanonicalOrEscapingPath_IsRefusedBeforeAstGrepStarts(string file)
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["ok.ts", file], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task FR19_AFullyQualifiedFilePath_IsRefusedBeforeAstGrepStarts()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, [Path.Combine(RepoRoot, "a.ts")], Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Empty(runner.Requests);
    }

    // DECISIONS P3-2 (h): one process while the whole command line fits in 24,000 characters (counted as Windows
    // quotes it), even with that line exactly at the limit.
    [Fact]
    public async Task ACommandLineAtTheLimit_IsOneProcess()
    {
        var files = await FilesPaddedToAsync(CommandLineBudget, [Rule("a"), Rule("b")]);
        var runner = new ScriptedRunner();

        await new AstGrepCheckEngine(runner, Paths).RunAsync([Rule("a"), Rule("b")], RepoRoot, files, Token);

        var request = Assert.Single(runner.Requests);
        Assert.Equal(CommandLineBudget, CommandLineLength(request));
    }

    // One character over: the files are split into batches, each within the limit, all rules in each.
    [Fact]
    public async Task ACommandLineJustOverTheLimit_SplitsTheFiles()
    {
        RuleCheck[] rules = [Rule("a"), Rule("b")];
        var files = await FilesPaddedToAsync(CommandLineBudget + 1, rules);
        var runner = new ScriptedRunner(EchoHits);

        var result = await new AstGrepCheckEngine(runner, Paths).RunAsync(rules, RepoRoot, files, Token);

        Assert.Equal(2, runner.Requests.Count);
        Assert.All(runner.Requests, request => Assert.True(CommandLineLength(request) <= CommandLineBudget));
        Assert.All(runner.Requests, request => Assert.Equal(["a", "b"], RuleIds(request)));
        Assert.Equal(files.Order(StringComparer.Ordinal), runner.Requests.SelectMany(FileArguments).Order(StringComparer.Ordinal));
        Assert.True(result.IsSuccess);
        Assert.Equal(ExpectedHits(rules, files), result.Value);
    }

    // Many rules and many files: rules are packed into groups of at most 12,000 characters and every rule meets every
    // file exactly once; the hits of all runs are merged and sorted.
    [Fact]
    public async Task ManyRulesAndFiles_AreBatched_AndEveryRuleMeetsEveryFileOnce()
    {
        var rules = Enumerable.Range(0, 60).Select(i => Rule($"rule-{i:D2}", new string('x', 400))).ToArray();
        var files = Enumerable.Range(0, 300).Select(i => $"src/feature-{i:D3}/{new string('f', 60)}.ts").ToArray();
        var runner = new ScriptedRunner(EchoHits);

        var result = await new AstGrepCheckEngine(runner, Paths).RunAsync(rules, RepoRoot, files, Token);

        Assert.True(runner.Requests.Count > 2);
        Assert.All(runner.Requests, request => Assert.True(CommandLineLength(request) <= CommandLineBudget));
        Assert.All(runner.Requests, request => Assert.True(ArgumentLength(InlineRules(request)) <= RuleGroupBudget));
        var pairs = runner.Requests.SelectMany(request => RuleIds(request).SelectMany(rule => FileArguments(request).Select(file => (rule, file)))).ToList();
        Assert.Equal(rules.Length * files.Length, pairs.Count);
        Assert.Equal(pairs.Count, pairs.Distinct().Count());
        Assert.True(result.IsSuccess);
        Assert.Equal(ExpectedHits(rules, files), result.Value);
    }

    [Fact]
    public async Task ManyRulesOnASnippet_RunInGroupsOnTheSameInput()
    {
        var rules = Enumerable.Range(0, 60).Select(i => Rule($"rule-{i:D2}", new string('x', 400))).ToArray();
        var runner = new ScriptedRunner(request => Output(0, string.Concat(RuleIds(request).Select(id => HitLine(id, "STDIN", 0) + "\n"))));

        var result = await new AstGrepCheckEngine(runner, Paths).RunOnSnippetAsync(rules, "console.log(1)\n", Token);

        Assert.True(runner.Requests.Count > 1);
        Assert.All(runner.Requests, request => Assert.True(CommandLineLength(request) <= CommandLineBudget));
        Assert.All(runner.Requests, request => Assert.Equal("console.log(1)\n"u8.ToArray(), request.StandardInput));
        Assert.True(result.IsSuccess);
        Assert.Equal(rules.Select(rule => new Hit(rule.RuleId, string.Empty, 1)), result.Value);
    }

    // DECISIONS P3-2 (j): ast-grep reads standard input in the first rule's language only, so a snippet runs once per
    // language, languages in ordinal order, rules in their given order within each; the hits are merged and sorted.
    [Fact]
    public async Task SnippetRules_RunOncePerLanguage_InOrdinalLanguageOrder()
    {
        RuleCheck[] rules = [Rule("a"), RuleIn("python", "b"), Rule("c"), RuleIn("csharp", "d")];
        var runner = new ScriptedRunner(request => Output(0, string.Concat(RuleIds(request).Select(id => HitLine(id, "STDIN", 0) + "\n"))));

        var result = await new AstGrepCheckEngine(runner, Paths).RunOnSnippetAsync(rules, "print(x);\n", Token);

        Assert.Equal([["d"], ["b"], ["a", "c"]], runner.Requests.Select(RuleIds));
        Assert.Equal([["csharp"], ["python"], ["typescript", "typescript"]], runner.Requests.Select(Languages));
        Assert.All(runner.Requests, request => Assert.Equal("print(x);\n"u8.ToArray(), request.StandardInput));
        Assert.True(result.IsSuccess);
        Assert.Equal(["a", "b", "c", "d"], result.Value.Select(hit => hit.RuleId));
    }

    // A failing language group fails the whole snippet run, even when an earlier group had hits.
    [Fact]
    public async Task AFailingLanguageGroup_FailsTheSnippetRun()
    {
        var runner = new ScriptedRunner(request => Languages(request)[0] == "typescript"
            ? Output(2, string.Empty, "boom")
            : Output(0, HitLine(RuleIds(request)[0], "STDIN", 0) + "\n"));

        var result = await new AstGrepCheckEngine(runner, Paths).RunOnSnippetAsync([Rule("a"), RuleIn("python", "b")], "x", Token);

        Assert.Equal(2, runner.Requests.Count);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    // A rule whose own JSON is over 12,000 characters can never be passed: it is the rule's fault, so RuleInvalid.
    [Fact]
    public async Task ARuleTooLargeToPass_IsRuleInvalid_WithoutStartingAstGrep()
    {
        var huge = Rule("huge", new string('x', RuleGroupBudget));
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var validate = await engine.ValidateAsync(huge, Token);
        var run = await engine.RunAsync([Rule("a"), huge], RepoRoot, ["a.ts"], Token);
        var snippet = await engine.RunOnSnippetAsync([huge], "x", Token);

        Assert.Equal(ErrorCode.RuleInvalid, validate.Error.Code);
        Assert.Contains("too large", validate.Error.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCode.RuleInvalid, run.Error.Code);
        Assert.Equal(ErrorCode.RuleInvalid, snippet.Error.Code);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task AFilePathTooLongForAnyBatch_IsCheckEngineFailed_WithoutStartingAstGrep()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts", new string('f', CommandLineBudget) + ".ts"], Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Empty(runner.Requests);
    }

    // A later batch failing fails the whole run: a partial result is never reported as complete.
    [Fact]
    public async Task AFailingBatch_FailsTheRun()
    {
        RuleCheck[] rules = [Rule("a")];
        var files = await FilesPaddedToAsync(CommandLineBudget + 1, rules);
        var runner = new ScriptedRunner(request => request.Arguments[^1] == files[^1] ? Output(2, string.Empty, "boom") : EchoHits(request));

        var result = await new AstGrepCheckEngine(runner, Paths).RunAsync(rules, RepoRoot, files, Token);

        Assert.Equal(2, runner.Requests.Count);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    [Fact]
    public async Task FR18_SnippetHits_HaveNoFile()
    {
        var runner = new ScriptedRunner(Output(0, HitLine("a", "STDIN", 2) + "\n"));
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunOnSnippetAsync([Rule("a")], "x\ny\nconsole.log(1)\n", Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("a", string.Empty, 3)], result.Value);
    }

    [Fact]
    public async Task NoOutput_GivesNoHits()
    {
        var engine = new AstGrepCheckEngine(new ScriptedRunner(Output(0, string.Empty)), Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task NoRulesOrNoFiles_StartNoProcess()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var noRules = await engine.RunAsync([], RepoRoot, ["a.ts"], Token);
        var noFiles = await engine.RunAsync([Rule("a")], RepoRoot, [], Token);
        var noSnippetRules = await engine.RunOnSnippetAsync([], "x", Token);

        Assert.Empty(noRules.Value);
        Assert.Empty(noFiles.Value);
        Assert.Empty(noSnippetRules.Value);
        Assert.Empty(runner.Requests);
    }

    // Exit 8 is ast-grep's "cannot parse rule"; its first stderr line is the message.
    [Fact]
    public async Task ExitEight_IsRuleInvalid_WithTheFirstErrorLine()
    {
        var runner = new ScriptedRunner(Output(8, string.Empty, "\nError: Cannot parse rule INLINE_RULES\nHelp: see the doc\n"));
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.ValidateAsync(Rule("a"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(new Error(ErrorCode.RuleInvalid, "Error: Cannot parse rule INLINE_RULES"), result.Error);
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(2, "Error: something broke")]
    [InlineData(-1, "")]
    public async Task AnyOtherNonZeroExit_IsCheckEngineFailed(int exitCode, string standardError)
    {
        var engine = new AstGrepCheckEngine(new ScriptedRunner(Output(exitCode, string.Empty, standardError)), Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    // A file ast-grep could not read is reported on stderr with exit 0; that run did not check everything.
    [Fact]
    public async Task AnErrorLineOnStandardError_WithExitZero_IsCheckEngineFailed()
    {
        var runner = new ScriptedRunner(Output(0, HitLine("a", "a.ts", 0) + "\n", "ERROR: gone.ts: The system cannot find the file specified. (os error 2)\n"));
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts", "gone.ts"], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Contains("gone.ts", result.Error.Message, StringComparison.Ordinal);
    }

    // A warning that is not an error line (for example about ignored custom languages) does not fail the run.
    [Fact]
    public async Task OtherStandardErrorText_WithExitZero_IsNotAFailure()
    {
        var runner = new ScriptedRunner(Output(0, string.Empty, "Warning: custom languages are ignored\n"));
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{"ruleId": "a", "file": "a.ts"}""")]
    [InlineData("""{"ruleId": "a", "file": "a.ts", "range": {"start": {"line": -1}}}""")]
    [InlineData("""{"ruleId": "a", "file": "a.ts", "range": {"start": {"line": "1"}}}""")]
    [InlineData("""{"ruleId": 7, "file": "a.ts", "range": {"start": {"line": 1}}}""")]
    [InlineData("""{"ruleId": "a", "range": {"start": {"line": 1}}}""")]
    public async Task AMalformedOutputLine_IsCheckEngineFailed(string line)
    {
        var engine = new AstGrepCheckEngine(new ScriptedRunner(Output(0, line + "\n")), Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    // Timeout, start failure and too much output come from the runner and are passed on unchanged (SPEC.md §4).
    [Theory]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.ProcessStartFailed)]
    [InlineData(ErrorCode.ProcessOutputTooLarge)]
    public async Task ARunnerFailure_IsPassedOn(ErrorCode code)
    {
        var failure = Result<ProcessOutput>.Failure(new Error(code, "runner said no"));
        var engine = new AstGrepCheckEngine(new ScriptedRunner(failure), Paths);

        var run = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);
        var validate = await engine.ValidateAsync(Rule("a"), Token);

        Assert.Equal(code, run.Error.Code);
        Assert.Equal(code, validate.Error.Code);
    }

    // R-SEC-16, DECISIONS P3-2 (c): a snippet is at most 1 MiB of UTF-8; one byte more starts no process.
    [Fact]
    public async Task ASnippetOfOneMiB_IsChecked()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunOnSnippetAsync([Rule("a")], new string('a', OneMiB - 2) + "é", Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(OneMiB, Assert.Single(runner.Requests).StandardInput!.Length);
    }

    [Fact]
    public async Task ASnippetOverOneMiB_IsCheckEngineFailed_WithoutStartingAstGrep()
    {
        var runner = new ScriptedRunner();
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunOnSnippetAsync([Rule("a")], new string('a', OneMiB - 1) + "é", Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Empty(runner.Requests);
    }

    // Nothing from a repository is ever the executable or the config: both come from Tenet's install, fully qualified.
    [Fact]
    public void FR19_TheBinaryAndConfigPaths_MustBeFullyQualified()
    {
        Assert.Throws<ArgumentException>(() => new AstGrepCheckEngine(new ScriptedRunner(), new AstGrepPaths("ast-grep", Paths.Config)));
        Assert.Throws<ArgumentException>(() => new AstGrepCheckEngine(new ScriptedRunner(), new AstGrepPaths(Paths.Binary, "sgconfig.yml")));
    }

    [Fact]
    public async Task Run_NeedsAFullyQualifiedRootAndRepoRelativeFiles()
    {
        var engine = new AstGrepCheckEngine(new ScriptedRunner(), Paths);

        await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync([Rule("a")], "repo", ["a.ts"], Token));
    }

    // The timeout comes from the TimeoutProcessRunner the caller wires in; the engine passes it on.
    [Fact]
    public async Task ATimeout_FromTheWiredInRunner_IsPassedOn()
    {
        var engine = new AstGrepCheckEngine(new TimeoutProcessRunner(new NeverFinishingRunner(), TimeSpan.FromMilliseconds(50)), Paths);

        var result = await engine.RunAsync([Rule("a")], RepoRoot, ["a.ts"], Token);

        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
    }

    private const int CommandLineBudget = 24_000;
    private const int RuleGroupBudget = 12_000;

    private static RuleCheck Rule(string id) => RuleIn("typescript", id);

    private static RuleCheck RuleIn(string language, string id) => new(id, language, ["**/*.ts"], Json("""{"pattern": "console.log($$$)"}"""));

    private static RuleCheck Rule(string id, string padding) =>
        new(id, "typescript", ["**/*.ts"], Json($$"""{"pattern": "console.log($$$)", "regex": "{{padding}}"}"""));

    // How long an argument is once Windows quotes it: a space, two quotes, and an escape before each quote or backslash.
    private static int ArgumentLength(string argument) =>
        argument.Length + 3 + argument.Count(character => character is '"' or '\\');

    private static int CommandLineLength(ProcessRequest request) =>
        ArgumentLength(request.FileName) + request.Arguments.Sum(ArgumentLength);

    // Two files, the second padded so that the command line for these rules is exactly `length` characters.
    private static async Task<string[]> FilesPaddedToAsync(int length, RuleCheck[] rules)
    {
        var probe = new ScriptedRunner();
        await new AstGrepCheckEngine(probe, Paths).RunAsync(rules, RepoRoot, ["a.ts", "b.ts"], Token);
        var padding = length - CommandLineLength(Assert.Single(probe.Requests));
        return ["a.ts", "b" + new string('p', padding) + ".ts"];
    }

    private static string[] RuleIds(ProcessRequest request) =>
        [.. InlineRules(request).Split("\n---\n").Select(line => JsonDocument.Parse(line).RootElement.GetProperty("id").GetString()!)];

    private static string[] Languages(ProcessRequest request) =>
        [.. InlineRules(request).Split("\n---\n").Select(line => JsonDocument.Parse(line).RootElement.GetProperty("language").GetString()!)];

    private static IEnumerable<string> FileArguments(ProcessRequest request) =>
        request.Arguments.Skip(request.Arguments.ToList().IndexOf("--") + 1);

    // ast-grep answering with a hit on the first line of every requested file for every rule it was given.
    private static Result<ProcessOutput> EchoHits(ProcessRequest request) =>
        Output(0, string.Concat(RuleIds(request).SelectMany(id => FileArguments(request).Select(file => HitLine(id, file, 0) + "\n"))));

    private static IEnumerable<Hit> ExpectedHits(IEnumerable<RuleCheck> rules, IEnumerable<string> files) =>
        rules.SelectMany(rule => files.Select(file => new Hit(rule.RuleId, file, 1)))
            .OrderBy(hit => hit.File, StringComparer.Ordinal)
            .ThenBy(hit => hit.Line)
            .ThenBy(hit => hit.RuleId, StringComparer.Ordinal);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string InlineRules(ProcessRequest request) => request.Arguments[request.Arguments.ToList().IndexOf("--inline-rules") + 1];

    private static string HitLine(string ruleId, string file, int line) =>
        $$$"""{"text":"console.log(1)","range":{"byteOffset":{"start":0,"end":14},"start":{"line":{{{line}}},"column":0},"end":{"line":{{{line}}},"column":14}},"file":"{{{file}}}","lines":"console.log(1)","language":"TypeScript","ruleId":"{{{ruleId}}}","severity":"hint","note":null,"message":""}""";

    private static Result<ProcessOutput> Output(int exitCode, string standardOutput, string standardError = "") =>
        Result<ProcessOutput>.Success(new ProcessOutput(exitCode, standardOutput, standardError));

    private sealed class ScriptedRunner(Func<ProcessRequest, Result<ProcessOutput>> answer) : IProcessRunner
    {
        public ScriptedRunner(Result<ProcessOutput>? answer = null)
            : this(_ => answer ?? Output(0, string.Empty))
        {
        }

        public List<ProcessRequest> Requests { get; } = [];

        public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private sealed class NeverFinishingRunner : IProcessRunner
    {
        public async Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Output(0, string.Empty);
        }
    }
}

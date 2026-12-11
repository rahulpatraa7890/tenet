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

    // SPEC.md §1, R-PAT-2: the adapter turns 0-based lines into 1-based ones and backslashes into forward slashes.
    [Fact]
    public async Task FR10_HitsAreReadFromTheJsonStream()
    {
        var runner = new ScriptedRunner(Output(0, HitLine("a", "src\\\\routes\\\\a.ts", 0) + "\n" + HitLine("b", "lib/b.ts", 41) + "\n"));
        var engine = new AstGrepCheckEngine(runner, Paths);

        var result = await engine.RunAsync([Rule("a"), Rule("b")], RepoRoot, ["src/routes/a.ts", "lib/b.ts"], Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("a", "src/routes/a.ts", 1), new Hit("b", "lib/b.ts", 42)], result.Value);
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
        await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync([Rule("a")], RepoRoot, [Path.Combine(RepoRoot, "a.ts")], Token));
    }

    private static RuleCheck Rule(string id) => new(id, "typescript", ["**/*.ts"], Json("""{"pattern": "console.log($$$)"}"""));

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

    private sealed class ScriptedRunner(Result<ProcessOutput>? answer = null) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(answer ?? Output(0, string.Empty));
        }
    }
}

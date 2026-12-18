using Tenet.Checks.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.AstGrep;

/// <summary>
/// ast-grep-specific behaviour against the real pinned binary, including the hostile-repository fixtures of
/// R-TEST-11 (SPEC.md §7.13; DECISIONS P3-2).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AstGrepEngineIntegrationTests
{
    private const string ConsoleLog = """{"pattern": "console.log($$$)"}""";
    private const string ConsoleLogArgs = """{"pattern": "console.log($$$A)"}""";
    private const string PrintCall = """{"pattern": "print($A)"}""";

    private readonly AstGrepCheckEngine engine =
        new(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // SPEC.md §7.8 step 2; DECISIONS W4-f T4.15-1, T4.3-6: in the same single run, a rule run with its fix gives each hit
    // the concrete replacement, never the template with its $ variables; a rule without a fix gives none.
    [Fact]
    public async Task FR24_ARuleRunWithItsFix_GivesEachHitTheConcreteReplacement()
    {
        using var repo = new ScratchFolder();
        repo.Write("a.ts", "console.log(order);\nconsole.log(1);\n");

        var result = await engine.RunAsync(
            [PinnedAstGrep.Rule("r1", ConsoleLogArgs) with { Fix = "logger.info($$$A)" }, PinnedAstGrep.Rule("r2", ConsoleLogArgs)], repo.Root, ["a.ts"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(
            [new Hit("r1", "a.ts", 1, "logger.info(order)"), new Hit("r2", "a.ts", 1), new Hit("r1", "a.ts", 2, "logger.info(1)"), new Hit("r2", "a.ts", 2)],
            result.Value);
    }

    // ast-grep otherwise reads sgconfig.yml from its working directory; an invalid one would stop every scan.
    [Fact]
    public async Task FR19_AnInvalidSgconfigInTheRepository_HasNoEffect()
    {
        using var repo = new ScratchFolder();
        repo.Write("sgconfig.yml", "ruleDirs: [unclosed\n");
        repo.Write("a.ts", "console.log(1);\n");

        var result = await engine.RunAsync([PinnedAstGrep.Rule("r1", ConsoleLog)], repo.Root, ["a.ts"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new Hit("r1", "a.ts", 1)], result.Value);
    }

    // A repository's rule, utility and language folders are never loaded: its planted match-everything rule never
    // runs, and its utility rule cannot be referred to.
    [Fact]
    public async Task FR19_RulesAndUtilitiesFromTheRepositoryConfig_AreNeverLoaded()
    {
        using var repo = new ScratchFolder();
        repo.Write("sgconfig.yml", "ruleDirs: [evil-rules]\nutilDirs: [evil-utils]\n");
        repo.Write("evil-rules/evil.yml", "id: evil\nlanguage: typescript\nrule:\n  kind: program\n");
        repo.Write("evil-utils/any-call.yml", "id: any-call\nlanguage: typescript\nrule:\n  kind: call_expression\n");
        repo.Write("a.ts", "console.log(1);\n");

        var planted = await engine.RunAsync([PinnedAstGrep.Rule("r1", ConsoleLog)], repo.Root, ["a.ts"], Token);
        var utility = await engine.RunAsync([PinnedAstGrep.Rule("r2", """{"matches": "any-call"}""")], repo.Root, ["a.ts"], Token);

        Assert.True(planted.IsSuccess);
        Assert.Equal([new Hit("r1", "a.ts", 1)], planted.Value);
        Assert.False(utility.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, utility.Error.Code);
    }

    // The rule object stays inside "rule": a rule file cannot raise ast-grep's severity (which would turn hits into a
    // failed exit) or add top-level keys of its own.
    [Fact]
    public async Task FR19_KeysInsideTheRuleObject_CannotReachTheTopLevel()
    {
        var result = await engine.ValidateAsync(
            PinnedAstGrep.Rule("r1", """{"pattern": "console.log($$$)", "severity": "error"}"""), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, result.Error.Code);
    }

    // An id or language holding line breaks and a document separator stays one JSON string on one line.
    [Fact]
    public async Task FR19_LineBreaksAndSeparatorsInTextFields_CannotAddARule()
    {
        const string Injected = "x\n---\nid: evil\nlanguage: typescript\nseverity: error\nrule:\n  kind: program\n";
        using var repo = new ScratchFolder();
        repo.Write("a.ts", "console.log(1);\n");

        var byId = await engine.RunAsync([PinnedAstGrep.Rule(Injected, ConsoleLog)], repo.Root, ["a.ts"], Token);
        var byLanguage = await engine.ValidateAsync(PinnedAstGrep.Rule("r1", ConsoleLog, language: "typescript\n---\n" + Injected), Token);

        Assert.True(byId.IsSuccess, byId.IsSuccess ? null : byId.Error.Message);
        Assert.Equal([new Hit(Injected, "a.ts", 1)], byId.Value);
        Assert.False(byLanguage.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, byLanguage.Error.Code);
    }

    [Fact]
    public async Task AnUnknownLanguage_IsRuleInvalid()
    {
        var result = await engine.ValidateAsync(PinnedAstGrep.Rule("r1", ConsoleLog, language: "klingon"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, result.Error.Code);
    }

    // A repository file whose name looks like an option is still a file (the paths follow "--").
    [Fact]
    public async Task FR19_AFileNamedLikeAnOption_IsCheckedAsAFile()
    {
        using var repo = new ScratchFolder();
        repo.Write("--json.ts", "console.log(1);\n");

        var result = await engine.RunAsync([PinnedAstGrep.Rule("r1", ConsoleLog)], repo.Root, ["--json.ts"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new Hit("r1", "--json.ts", 1)], result.Value);
    }

    // SPEC.md §7.8: a git-ignored file named explicitly is still scanned.
    [Fact]
    public async Task AGitIgnoredFile_NamedExplicitly_IsChecked()
    {
        using var repo = new ScratchFolder();
        repo.Write(".gitignore", "ignored.ts\n");
        repo.Write(".ignore", "ignored.ts\n");
        repo.Write("ignored.ts", "console.log(1);\n");

        var result = await engine.RunAsync([PinnedAstGrep.Rule("r1", ConsoleLog)], repo.Root, ["ignored.ts"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new Hit("r1", "ignored.ts", 1)], result.Value);
    }

    // ast-grep reports a missing file on stderr and still exits 0; Tenet does not take that as "no hits".
    [Fact]
    public async Task AMissingFile_IsCheckEngineFailed()
    {
        using var repo = new ScratchFolder();

        var result = await engine.RunAsync([PinnedAstGrep.Rule("r1", ConsoleLog)], repo.Root, ["gone.ts"], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    // Files in nested folders are reported with forward slashes on every OS.
    [Fact]
    public async Task FR10_NestedFiles_AreReportedWithForwardSlashes()
    {
        using var repo = new ScratchFolder();
        repo.Write("src/routes/deep/a.ts", "\n\nconsole.log(1);\n");

        var result = await engine.RunAsync(
            [PinnedAstGrep.Rule("r1", ConsoleLog, ["src/routes/**/*.ts"])], repo.Root, ["src/routes/deep/a.ts"], Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r1", "src/routes/deep/a.ts", 3)], result.Value);
    }

    // DECISIONS P3-2 (h): more files than one command line holds are checked in batches, with every hit kept.
    [Fact]
    public async Task FR10_FilesPastTheCommandLineLimit_AreAllChecked()
    {
        using var repo = new ScratchFolder();
        var files = Enumerable.Range(0, 200).Select(i => $"src/{new string('f', 120)}-{i:D3}.ts").ToArray();
        foreach (var file in files)
        {
            repo.Write(file, "console.log(1);\n");
        }

        var result = await engine.RunAsync([PinnedAstGrep.Rule("r1", ConsoleLog)], repo.Root, files, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(files.Order(StringComparer.Ordinal).Select(file => new Hit("r1", file, 1)), result.Value);
    }

    // DECISIONS P3-2 (j): ast-grep parses standard input in the first rule's language only, so a rule in another
    // language listed after it would silently never hit. `print(x);` is a call in all three languages; each rule must
    // hit whatever the order the rules come in.
    [Theory]
    [InlineData("python", "csharp", "javascript")]
    [InlineData("javascript", "python", "csharp")]
    [InlineData("csharp", "javascript", "python")]
    public async Task FR18_SnippetRulesInDifferentLanguages_AllHit(string first, string second, string third)
    {
        RuleCheck[] rules = [.. new[] { first, second, third }.Select(language => PinnedAstGrep.Rule(language, PrintCall, language: language))];

        var result = await engine.RunOnSnippetAsync(rules, "print(x);\n", Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(
            [new Hit("csharp", string.Empty, 1), new Hit("javascript", string.Empty, 1), new Hit("python", string.Empty, 1)],
            result.Value);
    }

    // On files ast-grep picks each file's language from its extension, so rules in several languages share one run.
    [Fact]
    public async Task FR10_FileRulesInDifferentLanguages_EachHitItsOwnFiles()
    {
        using var repo = new ScratchFolder();
        repo.Write("a.py", "print(x)\n");
        repo.Write("b.js", "print(x);\n");
        repo.Write("c.cs", "class C { void M() { print(x); } }\n");
        RuleCheck[] rules = [.. new[] { "python", "csharp", "javascript" }.Select(language => PinnedAstGrep.Rule(language, PrintCall, language: language))];

        var result = await engine.RunAsync(rules, repo.Root, ["a.py", "b.js", "c.cs"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal([new Hit("python", "a.py", 1), new Hit("javascript", "b.js", 1), new Hit("csharp", "c.cs", 1)], result.Value);
    }

    // The ARCHITECTURE.md §8 example rule works through the engine as written there.
    [Fact]
    public async Task FR10_TheArchitectureExampleRule_HitsTheImportAndTheCall()
    {
        const string DbViaRepository = """
            {"any": [
              {"kind": "import_statement", "has": {"field": "source", "regex": "(/|[\"'])db(/|[\"'])|prisma"}},
              {"pattern": "db.$METHOD($$$)"}
            ]}
            """;
        using var repo = new ScratchFolder();
        repo.Write("src/routes/orders.ts", "import { db } from \"../db\";\n\nexport function list() {\n  return db.query(\"select 1\");\n}\n");
        repo.Write("src/repositories/orders.ts", "import { db } from \"../db\";\n");

        var result = await engine.RunAsync(
            [PinnedAstGrep.Rule("db-via-repository", DbViaRepository, ["src/routes/**/*.ts"])],
            repo.Root,
            ["src/routes/orders.ts", "src/repositories/orders.ts"],
            Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [new Hit("db-via-repository", "src/routes/orders.ts", 1), new Hit("db-via-repository", "src/routes/orders.ts", 4)],
            result.Value.OrderBy(hit => hit.Line));
    }
}

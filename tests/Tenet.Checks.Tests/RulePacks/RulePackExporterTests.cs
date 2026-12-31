using System.Text.Json;
using Tenet.Checks.RulePacks;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Time;

namespace Tenet.Checks.Tests.RulePacks;

/// <summary>
/// <c>tenet rule export</c>'s service (SPEC.md §7.20 step 1; FR-25; DECISIONS P3-13 (1), (2), (3)): all or nothing, the
/// rules in id order with their test cases, without what belongs to the exporting repository, every text redacted again.
/// </summary>
public sealed class RulePackExporterTests
{
    private const string Secret = "AKIAABCDEFGHIJKLMNOP";
    private const string OutPath = "/work/acme-rules.yml";

    private readonly FakeRuleFiles ruleFiles = new();
    private readonly FakePacks packs = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RulePackExporter Exporter => new(ruleFiles, packs, Redactor.Create([]).Value, new FixedClock());

    [Fact]
    public async Task FR25_Export_WritesTheRulesInIdOrder_WithTheirTests_AndWithoutModeApprovalBacktestOrOrigin()
    {
        ruleFiles.Add(Rule("b-rule", RuleMode.Block, fix: "logger.info($$$)"), Tests("b-rule", ["logger.info(1);"], ["console.log(1);"]));
        ruleFiles.Add(Rule("a-rule", RuleMode.Off), Tests("a-rule", ["ok();"], ["bad();", "bad(2);"]));

        var exported = await Exporter.ExportAsync(["b-rule", "a-rule", "b-rule"], OutPath, Token);

        Assert.True(exported.IsSuccess, exported.IsSuccess ? null : exported.Error.Message);
        Assert.Equal(("acme-rules", 2), (exported.Value.Name, exported.Value.RuleCount));
        Assert.Empty(exported.Value.Warnings);
        var (path, pack) = Assert.Single(packs.Written);
        Assert.Equal(OutPath, path);
        Assert.Equal(("acme-rules", new DateOnly(2026, 12, 14)), (pack.Name, pack.ExportedAt));
        Assert.Equal(["a-rule", "b-rule"], pack.Rules.Select(rule => rule.Id));
        var b = pack.Rules[1];
        Assert.Equal(("Summary of b-rule.", "Why b-rule.", "Message of b-rule.", "logger.info($$$)"), (b.Summary, b.Rationale, b.Message, b.Fix));
        Assert.Equal(("b-rule", "typescript", """{"pattern":"console.log($$$)"}"""), (b.Check.RuleId, b.Check.Language, b.Check.Rule.GetRawText()));
        Assert.Equal(["src/**"], b.Check.Files);
        Assert.Equal(["logger.info(1);"], b.Valid);
        Assert.Equal(["console.log(1);"], b.Invalid);
    }

    // SPEC.md §5.8: test cases (and every text) are redacted before they are stored.
    [Fact]
    public async Task FR25_Export_RedactsTheTextsAndTestCases()
    {
        ruleFiles.Add(
            Rule("a-rule", RuleMode.Warn) with { Message = "Do not paste " + Secret + "." },
            Tests("a-rule", ["key = load();"], ["key = \"" + Secret + "\";"]));

        Assert.True((await Exporter.ExportAsync(["a-rule"], OutPath, Token)).IsSuccess);

        var rule = Assert.Single(Assert.Single(packs.Written).Pack.Rules);
        Assert.DoesNotContain(Secret, rule.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, rule.Invalid[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_ARuleObjectThatChangesUnderRedaction_IsNotExported()
    {
        using var secretRule = JsonDocument.Parse("{\"pattern\":\"" + Secret + "\"}");
        var rule = Rule("a-rule", RuleMode.Warn);
        ruleFiles.Add(rule with { Check = rule.Check with { Rule = secretRule.RootElement.Clone() } }, Tests("a-rule", ["a();"], ["b();"]));

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, exported.Error.Code);
        Assert.Contains("a-rule", exported.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, exported.Error.Message, StringComparison.Ordinal);
        Assert.Empty(packs.Written);
    }

    // DECISIONS P3-13 (1): written, with a warning, because import refuses it.
    [Fact]
    public async Task FR25_ARuleWithNoValidCase_IsWritten_WithAWarning()
    {
        ruleFiles.Add(Rule("a-rule", RuleMode.Warn), Tests("a-rule", [], ["bad();"]));

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.True(exported.IsSuccess);
        Assert.Equal(
            ["rule a-rule has no valid test case; tenet rule import refuses such a rule until one is added."],
            exported.Value.Warnings);
        Assert.Single(packs.Written);
    }

    [Theory]
    [InlineData("/work/Acme Rules.yml")]
    [InlineData("/work/123.yml")]
    [InlineData("/work/nul.yml")]
    [InlineData("/work/.yml")]
    public async Task FR25_APackNameThatIsNotASlug_IsAUsageError(string outPath)
    {
        ruleFiles.Add(Rule("a-rule", RuleMode.Warn), Tests("a-rule", ["a();"], ["b();"]));

        var exported = await Exporter.ExportAsync(["a-rule"], outPath, Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, exported.Error.Code);
        Assert.Empty(packs.Written);
    }

    [Fact]
    public async Task FR25_AnIdThatIsNotASlug_IsAUsageError()
    {
        var exported = await Exporter.ExportAsync(["../x"], OutPath, Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, exported.Error.Code);
        Assert.Empty(packs.Written);
    }

    // DECISIONS P3-13 (3): all or nothing.
    [Fact]
    public async Task FR25_AnUnknownId_WritesNothing()
    {
        ruleFiles.Add(Rule("a-rule", RuleMode.Warn), Tests("a-rule", ["a();"], ["b();"]));

        var exported = await Exporter.ExportAsync(["a-rule", "no-such-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.FileNotFound, exported.Error.Code);
        Assert.Equal("no approved rule has the id no-such-rule.", exported.Error.Message);
        Assert.Empty(packs.Written);
    }

    [Fact]
    public async Task FR25_ARuleFileThatDoesNotLoad_WritesNothing()
    {
        ruleFiles.Failures.Add(new RuleFileFailure("a-rule", new Error(ErrorCode.ConfigInvalid, ".tenet/rules/a-rule.yml: line 1, column 1: bad.")));

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, exported.Error.Code);
        Assert.Equal(".tenet/rules/a-rule.yml: line 1, column 1: bad.", exported.Error.Message);
        Assert.Empty(packs.Written);
    }

    [Fact]
    public async Task FR25_ARuleWithNoTestFile_WritesNothing()
    {
        ruleFiles.Add(Rule("a-rule", RuleMode.Warn), null);

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.FileNotFound, exported.Error.Code);
        Assert.Equal("rule a-rule has no rule test file .tenet/rules/tests/a-rule.test.yml; a pack carries each rule's tests.", exported.Error.Message);
        Assert.Empty(packs.Written);
    }

    [Fact]
    public async Task FR25_ATestFileThatDoesNotLoad_WritesNothing()
    {
        ruleFiles.Add(Rule("a-rule", RuleMode.Warn), null);
        ruleFiles.TestFailure = new Error(ErrorCode.ConfigInvalid, ".tenet/rules/tests/a-rule.test.yml: bad.");

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, exported.Error.Code);
        Assert.Empty(packs.Written);
    }

    [Fact]
    public async Task FR25_ARulesFolderThatCannotBeRead_WritesNothing()
    {
        ruleFiles.FolderFailure = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.PathIsLink, exported.Error.Code);
        Assert.Empty(packs.Written);
    }

    [Fact]
    public async Task FR25_AFailedWrite_IsReturned()
    {
        ruleFiles.Add(Rule("a-rule", RuleMode.Warn), Tests("a-rule", ["a();"], ["b();"]));
        packs.WriteFailure = new Error(ErrorCode.PathIsLink, "the pack file is a link.");

        var exported = await Exporter.ExportAsync(["a-rule"], OutPath, Token);

        Assert.Equal(ErrorCode.PathIsLink, exported.Error.Code);
    }

    private static RuleFile Rule(string id, RuleMode mode, string? fix = null)
    {
        using var rule = JsonDocument.Parse("""{"pattern":"console.log($$$)"}""");
        return new RuleFile(
            id,
            $"Summary of {id}.",
            $"Why {id}.",
            mode,
            [new WordsOrigin("someone")],
            new RuleBacktest(3, 1),
            "someone",
            new DateOnly(2026, 12, 1),
            new RuleCheck(id, "typescript", ["src/**"], rule.RootElement.Clone()),
            fix,
            $"Message of {id}.");
    }

    private static RuleTestFile Tests(string id, IReadOnlyList<string> valid, IReadOnlyList<string> invalid) => new(id, valid, invalid);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 12, 14, 23, 30, 0, TimeSpan.Zero);
    }

    private sealed class FakeRuleFiles : IRuleFileStore
    {
        private readonly List<RuleFile> rules = [];
        private readonly Dictionary<string, RuleTestFile?> tests = new(StringComparer.Ordinal);

        public List<RuleFileFailure> Failures { get; } = [];

        public Error? FolderFailure { get; set; }

        public Error? TestFailure { get; set; }

        public void Add(RuleFile rule, RuleTestFile? test)
        {
            rules.Add(rule);
            tests[rule.Id] = test;
        }

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(FolderFailure is { } failure
            ? Result<RuleFileSet>.Failure(failure)
            : Result<RuleFileSet>.Success(new RuleFileSet(rules, Failures)));

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => Task.FromResult(TestFailure is { } failure
            ? Result<RuleTestFile?>.Failure(failure)
            : Result<RuleTestFile?>.Success(tests.GetValueOrDefault(ruleId)));

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new InvalidOperationException("Export never saves a rule.");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used.");

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Export never saves tests.");
    }

    private sealed class FakePacks : IRulePackStore
    {
        public List<(string Path, RulePack Pack)> Written { get; } = [];

        public Error? WriteFailure { get; set; }

        public Task<Result<RulePackContents>> ReadAsync(string path, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Export never reads a pack.");

        public Task<Result> WriteAsync(string path, RulePack pack, CancellationToken cancellationToken)
        {
            if (WriteFailure is { } failure)
            {
                return Task.FromResult(Result.Failure(failure));
            }

            Written.Add((path, pack));
            return Task.FromResult(Result.Success());
        }
    }
}

using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Agent.Backtests;
using Tenet.Agent.Generation;
using Tenet.Agent.RulePacks;
using Tenet.Agent.Tests.Backtests;
using Tenet.Agent.Tests.Llm;
using Tenet.Checks.AstGrep;
using Tenet.Checks.Conflicts;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.RulePacks;

/// <summary>
/// <c>tenet rule import</c>'s service (SPEC.md §7.20 steps 2–5; FR-25; DECISIONS P3-13 (1), (6), (8)–(10)) over the real
/// rule parser, the pinned ast-grep, the real backtester on a throw-away git repository and a real database: each
/// imported rule is validated once, without retry and without any LLM, and becomes a proposed candidate, never a rule file.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RulePackImportServiceTests : IAsyncLifetime
{
    private const string Pack = "acme-rules";
    private const string Secret = "AKIAABCDEFGHIJKLMNOP";

    private readonly FakeRuleFiles ruleFiles = new();
    private AgentTestDatabase database = null!;
    private BacktestRepository repository = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SqliteRuleCandidateStore Candidates => new(database.Connections);

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        repository = await BacktestRepository.CreateAsync();
        repository.Write("src/a.ts", "console.log(1);\n");
        await repository.CommitAllAsync("a log");
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR25_AnImportedRule_BecomesAProposedCandidate_WithOriginImported_ItsPackAndSourceRule_AndItsCasesAsExamples()
    {
        var import = await ImportAsync(Entry(1, Rule("no-console", fix: "logger.info($$$ARGS)")));

        Assert.Null(import.Failure);
        var item = Assert.Single(import.Items);
        Assert.Equal((1, "no-console", "no-console", null, null), (item.Position, item.SourceRuleId, item.RuleId, item.Refusal, item.FixDropped));
        var candidate = (await Candidates.GetAsync(item.CandidateId!.Value, Token)).Value!;
        Assert.Equal((RuleCandidateOrigin.Imported, RuleCandidateStatus.Proposed, Pack, "no-console"), (candidate.Origin, candidate.Status, candidate.SourcePack, candidate.SourceRule));
        Assert.Null(candidate.ClusterId);
        Assert.Equal(("typescript", """{"pattern":"console.log($$$ARGS)"}""", "logger.info($$$ARGS)"), (candidate.Language, candidate.CheckBody, candidate.Fix));
        Assert.Equal(
            [
                new CandidateExample(CandidateExampleKind.Invalid, "console.log(1);", CandidateExampleSource.Pack),
                new CandidateExample(CandidateExampleKind.Valid, "logger.info(1);", CandidateExampleSource.Pack),
            ],
            candidate.Examples);
        using var evidence = JsonDocument.Parse(candidate.BacktestJson);
        Assert.Equal(1, evidence.RootElement.GetProperty("current_hit_count").GetInt32());
        Assert.Equal(0, ruleFiles.Saves);
    }

    // SPEC.md §7.20 step 4; DECISIONS P3-13 (8): rule files (also one that does not load), proposed candidates and ids given
    // earlier in the same import are taken.
    [Fact]
    public async Task FR25_AnIdInUse_GetsANumberedSuffix_AndTheSourceRuleKeepsTheOriginalId()
    {
        ruleFiles.Ids.Add("no-console");
        ruleFiles.FailedIds.Add("no-console-2");
        var first = await ImportAsync(Entry(1, Rule("no-console")));
        Assert.Equal("no-console-3", first.Items[0].RuleId);

        var second = await ImportAsync(Entry(1, Rule("no-console")), Entry(2, Rule("other-rule")));

        Assert.Equal(["no-console-4", "other-rule"], second.Items.Select(item => item.RuleId));
        var candidate = (await Candidates.GetAsync(second.Items[0].CandidateId!.Value, Token)).Value!;
        Assert.Equal(("no-console-4", "no-console"), (candidate.RuleId, candidate.SourceRule));
    }

    // DECISIONS P3-13 (6).
    [Fact]
    public async Task FR25_EveryRuleWithARepeatedId_IsRefused()
    {
        var import = await ImportAsync(Entry(1, Rule("no-console")), Entry(2, Rule("other-rule")), Entry(3, Rule("no-console")));

        Assert.Equal(
            [(1, "the id appears more than once in the pack."), (2, null), (3, "the id appears more than once in the pack.")],
            import.Items.Select(item => (item.Position, item.Refusal)));
        Assert.Equal(["other-rule"], (await Candidates.ListProposedAsync(Token)).Value.Select(candidate => candidate.RuleId));
    }

    // DECISIONS P3-13 (1), P3-4 e.
    [Fact]
    public async Task FR25_ARuleWithNoValidCase_IsRefused()
    {
        var import = await ImportAsync(Entry(1, Rule("no-console") with { Valid = [] }));

        Assert.Equal("a rule needs at least one valid test case to be imported (DECISIONS P3-4 e).", Assert.Single(import.Items).Refusal);
        Assert.Empty((await Candidates.ListProposedAsync(Token)).Value);
    }

    [Fact]
    public async Task FR25_AnEntryTheFormatRefused_IsListedWithItsProblem_AndTheOthersAreImported()
    {
        var import = await ImportAsync(new RulePackEntry(1, null, null, "the pack: line 9, column 5: 'id' must be a slug."), Entry(2, Rule("no-console")));

        Assert.Equal((1, null, "the pack: line 9, column 5: 'id' must be a slug."), (import.Items[0].Position, import.Items[0].SourceRuleId, import.Items[0].Refusal));
        Assert.NotNull(import.Items[1].CandidateId);
    }

    // SPEC.md §7.20 step 3: the validation of §7.5 step 2 once, without retry; a refusal names the case, never its code.
    [Theory]
    [InlineData("console.log($$$ARGS)", "debug(1);", "logger.info(1);", "The rule does not match invalid case 1, code it must match.")]
    [InlineData("$F($$$ARGS)", "console.log(1);", "logger.info(1);", "The rule matches valid case 1, code it must not match.")]
    public async Task FR25_ARuleThatFailsValidation_IsRefused_AndNothingIsStored(string pattern, string invalid, string valid, string reason)
    {
        var import = await ImportAsync(Entry(1, Rule("no-console", pattern: pattern) with { Invalid = [invalid], Valid = [valid] }));

        Assert.Equal(reason, Assert.Single(import.Items).Refusal);
        Assert.Empty((await Candidates.ListProposedAsync(Token)).Value);
    }

    [Fact]
    public async Task FR25_ARuleAstGrepRejects_IsRefused()
    {
        var import = await ImportAsync(Entry(1, Rule("no-console") with { Check = Check("no-console", """{"kind":"no_such_kind"}""") }));

        Assert.Equal("ast-grep did not accept the rule object.", Assert.Single(import.Items).Refusal);
    }

    // DECISIONS P3-13 (9): the fixed invalid case must equal any valid case, whitespace normalised.
    [Fact]
    public async Task FR25_AFixThatGivesAnyValidCase_IsKept()
    {
        var rule = Rule("no-console", fix: "logger.info($$$ARGS)") with { Invalid = ["console.log(1);", "console.log(2);"], Valid = ["other();", "logger.info(2);", "  logger.info(1);  "] };

        var import = await ImportAsync(Entry(1, rule));

        Assert.Null(Assert.Single(import.Items).FixDropped);
        Assert.Equal("logger.info($$$ARGS)", (await Candidates.GetAsync(import.Items[0].CandidateId!.Value, Token)).Value!.Fix);
    }

    [Theory]
    [InlineData("logger.warn($$$ARGS)", "The fix does not turn invalid case 1 into a valid case.")]
    [InlineData("console.log($$$ARGS)", "The fix does not turn invalid case 1 into a valid case.")]
    [InlineData("logger.info($$$MISSING)", "ast-grep did not accept the fix.")]
    public async Task FR25_AFixThatFails_IsDropped_AndTheCandidateKeepsTheReason(string fix, string reason)
    {
        var import = await ImportAsync(Entry(1, Rule("no-console", fix: fix)));

        var item = Assert.Single(import.Items);
        Assert.Equal(reason, item.FixDropped);
        var candidate = (await Candidates.GetAsync(item.CandidateId!.Value, Token)).Value!;
        Assert.Equal((null, reason), (candidate.Fix, candidate.FixRejectedReason));
    }

    [Fact]
    public async Task FR25_AFixThatAnApprovedRuleMatches_IsDropped()
    {
        ruleFiles.Approved.Add(Approved("no-logger-info", """{"pattern":"logger.info($$$A)"}"""));

        var import = await ImportAsync(Entry(1, Rule("no-console", fix: "logger.info($$$ARGS)")));

        Assert.Equal("An approved rule matches invalid case 1 after the fix.", Assert.Single(import.Items).FixDropped);
    }

    // R-SEC-1: cases are stored redacted.
    [Fact]
    public async Task FR25_TheCasesAreStoredRedacted()
    {
        var import = await ImportAsync(Entry(1, Rule("no-console") with { Invalid = ["console.log(\"" + Secret + "\");"] }));

        var candidate = (await Candidates.GetAsync(Assert.Single(import.Items).CandidateId!.Value, Token)).Value!;
        Assert.DoesNotContain(Secret, candidate.Examples[0].Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_ARuleObjectThatChangesUnderRedaction_IsRefused()
    {
        var import = await ImportAsync(Entry(1, Rule("no-console") with { Check = Check("no-console", "{\"regex\":\"" + Secret + "\"}") }));

        Assert.Equal(
            "the rule object changes under secret redaction, so it cannot be stored as validated.",
            Assert.Single(import.Items).Refusal);
    }

    [Fact]
    public async Task FR25_APackThatCannotBeRead_IsReturned_AndNothingIsStored()
    {
        var failure = new Error(ErrorCode.ConfigInvalid, "the pack: line 1, column 1: unknown key.");

        var import = await Service(new FakePacks(Result<RulePackContents>.Failure(failure))).ImportAsync("/work/acme-rules.yml", Token);

        Assert.Equal(failure, import.Error);
        Assert.Empty((await Candidates.ListProposedAsync(Token)).Value);
    }

    // DECISIONS P3-13 (8): a rules folder that cannot be read stores nothing.
    [Fact]
    public async Task FR25_ARulesFolderThatCannotBeRead_StoresNothing()
    {
        ruleFiles.FolderFailure = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");

        var import = await Service(new FakePacks(Contents(Entry(1, Rule("no-console"))))).ImportAsync("/work/acme-rules.yml", Token);

        Assert.Equal(ErrorCode.PathIsLink, import.Error.Code);
        Assert.Empty((await Candidates.ListProposedAsync(Token)).Value);
    }

    // DECISIONS P3-13 (10): a check engine failure stops the import; the candidates stored before it stay.
    [Fact]
    public async Task FR25_ACheckEngineFailure_StopsTheImport_AndKeepsTheCandidatesAlreadyStored()
    {
        var engine = new FailingEngine(repository.Engine()) { FailOnSnippet = "debug(9);" };

        var import = await ImportAsync(engine, Entry(1, Rule("no-console")), Entry(2, Rule("second-rule") with { Invalid = ["debug(9);"] }), Entry(3, Rule("third-rule")));

        Assert.Equal(ErrorCode.CheckEngineFailed, import.Failure!.Code);
        Assert.Equal([1], import.Items.Select(item => item.Position));
        Assert.Equal(["no-console"], (await Candidates.ListProposedAsync(Token)).Value.Select(candidate => candidate.RuleId));
    }

    private Task<RulePackImport> ImportAsync(params RulePackEntry[] entries) => ImportAsync(repository.Engine(), entries);

    private async Task<RulePackImport> ImportAsync(ICheckEngine engine, params RulePackEntry[] entries)
    {
        var imported = await Service(new FakePacks(Contents(entries)), engine).ImportAsync("/work/acme-rules.yml", Token);
        Assert.True(imported.IsSuccess, imported.IsSuccess ? null : imported.Error.Message);
        return imported.Value;
    }

    private RulePackImportService Service(FakePacks packs, ICheckEngine? engine = null)
    {
        var checks = engine ?? repository.Engine();
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));
        var parser = new CandidateRuleParser();
        var fixes = new FixValidator(
            parser, new AstGrepFixApplier(runner, BacktestRepository.AstGrep), checks, new RuleConflictChecker(ruleFiles, checks), database.Redactor);
        var backtester = new Backtester(
            repository.Client(), repository.Client(), repository.Index(), checks, repository.Root, 50, NullLogger<Backtester>.Instance, BacktestLimits.Default);
        return new RulePackImportService(packs, ruleFiles, Candidates, new RuleValidationLadder(parser, checks), fixes, backtester, database.Redactor);
    }

    private static Result<RulePackContents> Contents(params RulePackEntry[] entries) => Result<RulePackContents>.Success(new RulePackContents(Pack, entries));

    private static RulePackEntry Entry(int position, PackedRule rule) => new(position, rule.Id, rule, null);

    private static PackedRule Rule(string id, string pattern = "console.log($$$ARGS)", string? fix = null) => new(
        id,
        "No console.log in src.",
        "Logs go through the logger.",
        Check(id, $$"""{"pattern":"{{pattern}}"}"""),
        fix,
        "Use the logger.",
        ["logger.info(1);"],
        ["console.log(1);"]);

    private static RuleCheck Check(string id, string ruleJson)
    {
        using var document = JsonDocument.Parse(ruleJson);
        return new RuleCheck(id, "typescript", ["src/**"], document.RootElement.Clone());
    }

    private static RuleFile Approved(string id, string ruleJson) => new(
        id, "S.", "R.", RuleMode.Warn, [new WordsOrigin("someone")], new RuleBacktest(0, 0), "someone", new DateOnly(2026, 12, 1),
        Check(id, ruleJson), null, "M.");

    private sealed class FakePacks(Result<RulePackContents> contents) : IRulePackStore
    {
        public Task<Result<RulePackContents>> ReadAsync(string path, CancellationToken cancellationToken) => Task.FromResult(contents);

        public Task<Result> WriteAsync(string path, RulePack pack, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Import never writes a pack.");
    }

    // Approved rules for the conflict check, and the ids of rule files that load or do not.
    private sealed class FakeRuleFiles : IRuleFileStore
    {
        public List<string> Ids { get; } = [];

        public List<string> FailedIds { get; } = [];

        public List<RuleFile> Approved { get; } = [];

        public Error? FolderFailure { get; set; }

        public int Saves { get; private set; }

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(FolderFailure is { } failure
            ? Result<RuleFileSet>.Failure(failure)
            : Result<RuleFileSet>.Success(new RuleFileSet(
                [.. Approved, .. Ids.Select(id => RulePackImportServiceTests.Approved(id, """{"pattern":"never_called_xyz()"}"""))],
                [.. FailedIds.Select(id => new RuleFileFailure(id, new Error(ErrorCode.ConfigInvalid, "does not load.")))])));

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken)
        {
            Saves++;
            return Task.FromResult(Result.Success());
        }

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => throw new InvalidOperationException("Not used.");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used.");

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken)
        {
            Saves++;
            return Task.FromResult(Result.Success());
        }
    }

    // The real engine, failing on one snippet as a missing or crashing ast-grep would.
    private sealed class FailingEngine(ICheckEngine inner) : ICheckEngine
    {
        public string? FailOnSnippet { get; init; }

        public string Name => inner.Name;

        public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken) => inner.ValidateAsync(rule, cancellationToken);

        public Task<Result<IReadOnlyList<Hit>>> RunAsync(
            IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken) =>
            inner.RunAsync(rules, repoRoot, repoRelativeFiles, cancellationToken);

        public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken) =>
            snippet == FailOnSnippet
                ? Task.FromResult(Result<IReadOnlyList<Hit>>.Failure(new Error(ErrorCode.CheckEngineFailed, "ast-grep stopped.")))
                : inner.RunOnSnippetAsync(rules, snippet, cancellationToken);
    }
}

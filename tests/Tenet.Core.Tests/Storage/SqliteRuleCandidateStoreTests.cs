using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IRuleCandidateStore (SPEC.md §6, §7.5–§7.7, §7.17, §7.20; ARCHITECTURE.md §5 rule_candidates; DECISIONS P3-4)
// against a real temp-file database.
public sealed class SqliteRuleCandidateStoreTests : IAsyncLifetime
{
    private const string CheckBody = """{"pattern":"db.$METHOD($$$)"}""";

    private const string Backtest = """{"past_catches":2,"current_hits":0}""";
    private const string NewBacktest = """{"past_catches":5,"current_hits":3}""";

    private CorrectionStoreFixture fixture = null!;

    private SqliteRuleCandidateStore store = null!;

    public async ValueTask InitializeAsync()
    {
        fixture = await CorrectionStoreFixture.CreateAsync();
        store = new SqliteRuleCandidateStore(fixture.Database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    private StoreDatabase Database => fixture.Database;

    [Fact]
    public async Task FR07_AddLearned_StoresEveryFieldAsProposed_WithNoExamplesOfItsOwn()
    {
        var cluster = await ProposedClusterAsync(0);

        var id = (await store.AddAsync(NewRuleCandidate.Learned(cluster, Rule("db-via-repository"), Database.Redact(Backtest)), Token)).Value;

        Assert.NotNull(id);
        var candidate = (await store.GetAsync(id.Value, Token)).Value;
        Assert.NotNull(candidate);
        Assert.Equal(
            (id.Value, RuleCandidateOrigin.Learned, (long?)cluster, "db-via-repository", "Use the repository layer.", "Keeps queries in one place."),
            (candidate.Id, candidate.Origin, candidate.ClusterId, candidate.RuleId, candidate.Summary, candidate.Rationale));
        Assert.Equal(
            ("typescript", "ast-grep", CheckBody, (string?)null, (string?)null, "Database access belongs in src/repositories/."),
            (candidate.Language, candidate.CheckKind, candidate.CheckBody, candidate.Fix, candidate.FixRejectedReason, candidate.Message));
        Assert.Equal(["src/routes/**/*.ts", "src/api/*.ts"], candidate.Files);
        Assert.Empty(candidate.Examples);
        Assert.Equal(((string?)null, (string?)null, Backtest, RuleCandidateStatus.Proposed),
            (candidate.SourcePack, candidate.SourceRule, candidate.BacktestJson, candidate.Status));
    }

    // SPEC.md §7.7: review shows which examples the developer gave and which the LLM wrote.
    [Fact]
    public async Task FR22_AddWords_KeepsEachExamplesKindCodeAndSource()
    {
        var examples = new[]
        {
            Example(CandidateExampleKind.Invalid, "db.query(1);", CandidateExampleSource.Developer),
            Example(CandidateExampleKind.Invalid, "db.exec(2);", CandidateExampleSource.Llm),
            Example(CandidateExampleKind.Valid, "orderRepository.list();", CandidateExampleSource.Llm),
        };

        var id = (await store.AddAsync(NewRuleCandidate.Words(Rule("db-via-repository"), examples, Database.Redact(Backtest)), Token)).Value!.Value;

        var candidate = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal((RuleCandidateOrigin.Words, (long?)null), (candidate.Origin, candidate.ClusterId));
        Assert.Equal(
            [
                new CandidateExample(CandidateExampleKind.Invalid, "db.query(1);", CandidateExampleSource.Developer),
                new CandidateExample(CandidateExampleKind.Invalid, "db.exec(2);", CandidateExampleSource.Llm),
                new CandidateExample(CandidateExampleKind.Valid, "orderRepository.list();", CandidateExampleSource.Llm),
            ],
            candidate.Examples);
    }

    // SPEC.md §7.20 step 4: the pack name and the source rule id are stored in the candidate; a rejected fix keeps its reason.
    [Fact]
    public async Task FR25_AddImported_StoresThePackAndTheSourceRule()
    {
        var rule = Rule("db-via-repository-2") with { FixRejectedReason = Database.Redact("The fix did not reproduce a valid example.") };

        var id = (await store.AddAsync(
            NewRuleCandidate.Imported(rule, PackExamples(), "acme-backend-rules", "db-via-repository", Database.Redact(Backtest)), Token)).Value!.Value;

        var candidate = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal(
            (RuleCandidateOrigin.Imported, "db-via-repository-2", "acme-backend-rules", "db-via-repository", (string?)null, "The fix did not reproduce a valid example."),
            (candidate.Origin, candidate.RuleId, candidate.SourcePack, candidate.SourceRule, candidate.Fix, candidate.FixRejectedReason));
        Assert.All(candidate.Examples, example => Assert.Equal(CandidateExampleSource.Pack, example.Source));
    }

    [Fact]
    public async Task FR24_Add_StoresTheFix()
    {
        var rule = Rule("db-via-repository") with { Fix = Database.Redact("orderRepository.$METHOD($$$)") };

        var id = (await store.AddAsync(NewRuleCandidate.Words(rule, PackExamples(), Database.Redact(Backtest)), Token)).Value!.Value;

        Assert.Equal("orderRepository.$METHOD($$$)", (await store.GetAsync(id, Token)).Value!.Fix);
    }

    // DECISIONS P3-4 (agent's choice): a learned candidate comes from a proposed cluster, so approval can close it.
    [Theory]
    [InlineData("open")]
    [InlineData("closed")]
    public async Task AddLearned_ForAClusterThatIsNotProposed_StoresNothing(string status)
    {
        var cluster = await ProposedClusterAsync(0);
        await Database.ExecuteAsync($"UPDATE clusters SET status = '{status}' WHERE id = {cluster};");

        var added = await store.AddAsync(NewRuleCandidate.Learned(cluster, Rule("a"), Database.Redact(Backtest)), Token);

        Assert.True(added.IsSuccess);
        Assert.Null(added.Value);
        Assert.Equal(0L, await Database.ScalarAsync("SELECT COUNT(*) FROM rule_candidates;"));
    }

    [Fact]
    public async Task AddLearned_ForAnUnknownCluster_StoresNothing()
    {
        var added = await store.AddAsync(NewRuleCandidate.Learned(42, Rule("a"), Database.Redact(Backtest)), Token);

        Assert.True(added.IsSuccess);
        Assert.Null(added.Value);
    }

    // DECISIONS P3-4 b: at most one candidate per cluster, ever.
    [Fact]
    public async Task AddLearned_ASecondTimeForOneCluster_StoresNothing()
    {
        var cluster = await ProposedClusterAsync(0);
        Assert.NotNull((await store.AddAsync(NewRuleCandidate.Learned(cluster, Rule("a"), Database.Redact(Backtest)), Token)).Value);

        var second = await store.AddAsync(NewRuleCandidate.Learned(cluster, Rule("b"), Database.Redact(Backtest)), Token);

        Assert.True(second.IsSuccess);
        Assert.Null(second.Value);
        Assert.Equal(1L, await Database.ScalarAsync("SELECT COUNT(*) FROM rule_candidates;"));
    }

    // DECISIONS P3-4 b: a rule id is held by one proposed candidate at a time; a decided one frees it.
    [Fact]
    public async Task Add_WithARuleIdOfAnotherProposedCandidate_IsRuleIdInUse()
    {
        var first = (await store.AddAsync(NewRuleCandidate.Words(Rule("a"), PackExamples(), Database.Redact(Backtest)), Token)).Value!.Value;

        var second = await store.AddAsync(NewRuleCandidate.Words(Rule("a"), PackExamples(), Database.Redact(Backtest)), Token);

        Assert.False(second.IsSuccess);
        Assert.Equal(ErrorCode.RuleIdInUse, second.Error.Code);

        Assert.True((await store.TransitionAsync(first, RuleCandidateStatus.Rejected, Token)).Value);
        Assert.NotNull((await store.AddAsync(NewRuleCandidate.Words(Rule("a"), PackExamples(), Database.Redact(Backtest)), Token)).Value);
    }

    // DECISIONS P3-4 g: keys are slugs and the language a canonical ast-grep name; a refused value is never echoed.
    [Theory]
    [InlineData("../x", "pack", "source", "typescript")]
    [InlineData("nul", "pack", "source", "typescript")]
    [InlineData("2024", "pack", "source", "typescript")]
    [InlineData("rule", "2024", "source", "typescript")]
    [InlineData("rule", "pack", "2024", "typescript")]
    [InlineData("rule", "Acme Pack", "source", "typescript")]
    [InlineData("rule", "pack", "x/../y", "typescript")]
    [InlineData("rule", "pack", "source", "TypeScriptX")]
    public async Task Add_WithAKeyOutOfItsForm_IsKeyFormatInvalid_AndNotEchoed(string ruleId, string pack, string sourceRule, string language)
    {
        var rule = Rule(ruleId) with { Language = language };

        var added = await store.AddAsync(NewRuleCandidate.Imported(rule, PackExamples(), pack, sourceRule, Database.Redact(Backtest)), Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        foreach (var value in new[] { ruleId, pack, sourceRule, language }.Where(value => value is not ("rule" or "pack" or "source" or "typescript")))
        {
            Assert.DoesNotContain(value, added.Error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(0L, await Database.ScalarAsync("SELECT COUNT(*) FROM rule_candidates;"));
    }

    // DECISIONS P3-4 e: words and imported candidates hold at least one invalid and one valid example.
    [Theory]
    [InlineData(CandidateExampleKind.Invalid)]
    [InlineData(CandidateExampleKind.Valid)]
    public void WordsOrImported_WithoutAnExampleOfEachKind_IsRefused(CandidateExampleKind only)
    {
        NewCandidateExample[] examples = [Example(only, "x();", CandidateExampleSource.Developer)];

        Assert.Throws<ArgumentException>(() => NewRuleCandidate.Words(Rule("a"), examples, Database.Redact(Backtest)));
        Assert.Throws<ArgumentException>(() => NewRuleCandidate.Imported(Rule("a"), examples, "p", "r", Database.Redact(Backtest)));
    }

    // SPEC.md §7.19 step 2: a rejected fix is dropped and only its reason kept.
    [Fact]
    public void ACandidate_WithAFixAndAFixRejectedReason_IsRefused()
    {
        var rule = Rule("a") with { Fix = Database.Redact("f"), FixRejectedReason = Database.Redact("why") };

        Assert.Throws<ArgumentException>(() => NewRuleCandidate.Learned(1, rule, Database.Redact(Backtest)));
    }

    [Fact]
    public async Task Get_AnUnknownCandidate_ReturnsNull()
    {
        Assert.Null((await store.GetAsync(7, Token)).Value);
    }

    // SPEC.md §7.7: review shows the proposed candidates one at a time, in the order they were stored (DECISIONS P3-4 h).
    [Fact]
    public async Task FR09_ListProposed_ReturnsOnlyProposedCandidatesById()
    {
        var first = await AddWordsAsync("a");
        var approved = await AddWordsAsync("b");
        var rejected = await AddWordsAsync("c");
        var last = await AddWordsAsync("d");
        await store.TransitionAsync(approved, RuleCandidateStatus.Approved, Token);
        await store.TransitionAsync(rejected, RuleCandidateStatus.Rejected, Token);

        var listed = (await store.ListProposedAsync(Token)).Value;

        Assert.Equal([first, last], listed.Select(candidate => candidate.Id));
    }

    // DECISIONS P3-4 c: approving or rejecting a learned candidate closes its cluster in the same transaction.
    [Theory]
    [InlineData(RuleCandidateStatus.Approved, "approved")]
    [InlineData(RuleCandidateStatus.Rejected, "rejected")]
    public async Task FR09_DecidingALearnedCandidate_ClosesItsCluster(RuleCandidateStatus to, string closeReason)
    {
        var cluster = await ProposedClusterAsync(0);
        var id = (await store.AddAsync(NewRuleCandidate.Learned(cluster, Rule("a"), Database.Redact(Backtest)), Token)).Value!.Value;

        var moved = await store.TransitionAsync(id, to, Token);

        Assert.True(moved.Value);
        Assert.Equal(to, (await store.GetAsync(id, Token)).Value!.Status);
        var closed = (await fixture.Clusters.GetAsync(cluster, Token)).Value!;
        Assert.Equal((ClusterStatus.Closed, closeReason), (closed.Status, closed.CloseReason));
    }

    [Fact]
    public async Task FR09_DecidingAWordsCandidate_ChangesNoCluster()
    {
        var cluster = await ProposedClusterAsync(0);
        var id = await AddWordsAsync("a");

        Assert.True((await store.TransitionAsync(id, RuleCandidateStatus.Approved, Token)).Value);

        Assert.Equal(ClusterStatus.Proposed, (await fixture.Clusters.GetAsync(cluster, Token)).Value!.Status);
    }

    // R-PAT-8: only proposed → approved / rejected; the candidate stays as it was.
    [Theory]
    [InlineData(RuleCandidateStatus.Approved, RuleCandidateStatus.Rejected)]
    [InlineData(RuleCandidateStatus.Rejected, RuleCandidateStatus.Approved)]
    [InlineData(RuleCandidateStatus.Approved, RuleCandidateStatus.Proposed)]
    public async Task FR09_AMoveTheLifecycleRefuses_IsTransitionNotAllowed(RuleCandidateStatus first, RuleCandidateStatus then)
    {
        var id = await AddWordsAsync("a");
        await store.TransitionAsync(id, first, Token);

        var moved = await store.TransitionAsync(id, then, Token);

        Assert.False(moved.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
        Assert.Equal(first, (await store.GetAsync(id, Token)).Value!.Status);
    }

    // The cluster's own lifecycle refuses closing a cluster that is not proposed; nothing of the move is kept.
    [Fact]
    public async Task FR09_DecidingALearnedCandidateWhoseClusterIsNotProposed_ChangesNothing()
    {
        var cluster = await ProposedClusterAsync(0);
        var id = (await store.AddAsync(NewRuleCandidate.Learned(cluster, Rule("a"), Database.Redact(Backtest)), Token)).Value!.Value;
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'closed', close_reason = 'not_expressible' WHERE id = {cluster};");

        var moved = await store.TransitionAsync(id, RuleCandidateStatus.Approved, Token);

        Assert.False(moved.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, moved.Error.Code);
        Assert.Equal(RuleCandidateStatus.Proposed, (await store.GetAsync(id, Token)).Value!.Status);
        Assert.Equal("not_expressible", (await fixture.Clusters.GetAsync(cluster, Token)).Value!.CloseReason);
    }

    [Fact]
    public async Task Transition_OfAnUnknownCandidate_ReturnsFalse()
    {
        var moved = await store.TransitionAsync(7, RuleCandidateStatus.Approved, Token);

        Assert.True(moved.IsSuccess);
        Assert.False(moved.Value);
    }

    // SPEC.md §7.7, DECISIONS P3-9 (b), (v): an edit replaces the editable fields and the backtest evidence; id, language,
    // origin, examples and status stay.
    [Fact]
    public async Task FR09_UpdateRule_ReplacesTheEditedFieldsAndTheEvidence_AndKeepsTheRest()
    {
        var id = await AddWordsAsync("db-via-repository");
        var update = new CandidateRuleUpdate(
            Database.Redact("Call the repository."),
            Database.Redact("One place for queries."),
            [Database.Redact("src/**/*.ts")],
            Database.Redact("""{"pattern":"db.query($$$)"}"""),
            Database.Redact("Use orderRepository."),
            Database.Redact(NewBacktest));

        var updated = await store.UpdateRuleAsync(id, update, Token);

        Assert.True(updated.IsSuccess, updated.IsSuccess ? null : updated.Error.Message);
        Assert.True(updated.Value);
        var candidate = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal(
            ("Call the repository.", "One place for queries.", """{"pattern":"db.query($$$)"}""", "Use orderRepository."),
            (candidate.Summary, candidate.Rationale, candidate.CheckBody, candidate.Message));
        Assert.Equal(["src/**/*.ts"], candidate.Files);
        Assert.Equal(
            ("db-via-repository", "typescript", RuleCandidateOrigin.Words, NewBacktest, RuleCandidateStatus.Proposed, 2),
            (candidate.RuleId, candidate.Language, candidate.Origin, candidate.BacktestJson, candidate.Status, candidate.Examples.Count));
    }

    // DECISIONS W4-e: an edit of the rule or the globs drops the stored fix and stores the reason, in the same update.
    [Fact]
    public async Task FR24_UpdateRule_WithADroppedFixReason_ClearsTheFix_AndStoresTheReason()
    {
        var id = await AddWordsAsync("db-via-repository", Database.Redact("orderRepository.$METHOD($$$)"));

        var updated = await store.UpdateRuleAsync(id, Update() with { DroppedFixReason = Database.Redact("the rule was edited") }, Token);

        Assert.True(updated.Value);
        var candidate = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal(((string?)null, "the rule was edited", "s"), (candidate.Fix, candidate.FixRejectedReason, candidate.Summary));
    }

    // DECISIONS W4-e: any other edit keeps the stored fix.
    [Fact]
    public async Task FR24_UpdateRule_WithoutADroppedFixReason_KeepsTheFix()
    {
        var id = await AddWordsAsync("db-via-repository", Database.Redact("orderRepository.$METHOD($$$)"));

        await store.UpdateRuleAsync(id, Update(), Token);

        var candidate = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal(("orderRepository.$METHOD($$$)", (string?)null), (candidate.Fix, candidate.FixRejectedReason));
    }

    [Fact]
    public async Task FR09_UpdateRule_OfADecidedCandidate_IsTransitionNotAllowed_AndChangesNothing()
    {
        var id = await AddWordsAsync("db-via-repository");
        await store.TransitionAsync(id, RuleCandidateStatus.Rejected, Token);

        var updated = await store.UpdateRuleAsync(id, Update(), Token);

        Assert.Equal(ErrorCode.TransitionNotAllowed, updated.Error.Code);
        Assert.Equal("Use the repository layer.", (await store.GetAsync(id, Token)).Value!.Summary);
    }

    [Fact]
    public async Task FR09_UpdateRule_OfAnUnknownCandidate_ReturnsFalse()
    {
        var updated = await store.UpdateRuleAsync(7, Update(), Token);

        Assert.True(updated.IsSuccess);
        Assert.False(updated.Value);
    }

    // DECISIONS P3-6b c: tenet backtest <candidate-id> replaces a proposed candidate's evidence.
    [Fact]
    public async Task FR08_UpdateBacktest_OfAProposedCandidate_ReplacesItsEvidence()
    {
        var id = await AddWordsAsync("a");
        const string evidence = """{"version":1,"commits_scanned":3}""";

        var updated = await store.UpdateBacktestAsync(id, Database.Redact(evidence), Token);

        Assert.True(updated.Value);
        var candidate = (await store.GetAsync(id, Token)).Value!;
        Assert.Equal((evidence, RuleCandidateStatus.Proposed), (candidate.BacktestJson, candidate.Status));
    }

    [Theory]
    [InlineData(RuleCandidateStatus.Approved)]
    [InlineData(RuleCandidateStatus.Rejected)]
    public async Task FR08_UpdateBacktest_OfADecidedCandidate_IsTransitionNotAllowed_AndChangesNothing(RuleCandidateStatus decided)
    {
        var id = await AddWordsAsync("a");
        await store.TransitionAsync(id, decided, Token);

        var updated = await store.UpdateBacktestAsync(id, Database.Redact("""{"version":1}"""), Token);

        Assert.False(updated.IsSuccess);
        Assert.Equal(ErrorCode.TransitionNotAllowed, updated.Error.Code);
        Assert.Equal(Backtest, (await store.GetAsync(id, Token)).Value!.BacktestJson);
    }

    [Fact]
    public async Task UpdateBacktest_OfAnUnknownCandidate_ReturnsFalse()
    {
        var updated = await store.UpdateBacktestAsync(7, Database.Redact("""{"version":1}"""), Token);

        Assert.True(updated.IsSuccess);
        Assert.False(updated.Value);
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private CandidateRuleUpdate Update() => new(
        Database.Redact("s"), Database.Redact("r"), [Database.Redact("src/*.ts")], Database.Redact(CheckBody), Database.Redact("m"), Database.Redact(NewBacktest));

    private NewCandidateRule Rule(string ruleId) => new(
        ruleId,
        Database.Redact("Use the repository layer."),
        Database.Redact("Keeps queries in one place."),
        "typescript",
        [Database.Redact("src/routes/**/*.ts"), Database.Redact("src/api/*.ts")],
        Database.Redact(CheckBody),
        null,
        null,
        Database.Redact("Database access belongs in src/repositories/."));

    private NewCandidateExample Example(CandidateExampleKind kind, string code, CandidateExampleSource source) =>
        new(kind, Database.Redact(code), source);

    private NewCandidateExample[] PackExamples() =>
    [
        Example(CandidateExampleKind.Invalid, "db.query(1);", CandidateExampleSource.Pack),
        Example(CandidateExampleKind.Valid, "orderRepository.list();", CandidateExampleSource.Pack),
    ];

    private async Task<long> AddWordsAsync(string ruleId, Redacted<string>? fix = null) =>
        (await store.AddAsync(NewRuleCandidate.Words(Rule(ruleId) with { Fix = fix }, PackExamples(), Database.Redact(Backtest)), Token)).Value!.Value;

    private async Task<long> ProposedClusterAsync(long lineOffset)
    {
        var correction = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, lineOffset));
        var cluster = (await fixture.Clusters.AddAsync(new NewCluster(Database.Redact("r"), CorrectionStoreFixture.At), correction, Token)).Value!.Value;
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id = {cluster};");
        return cluster;
    }
}

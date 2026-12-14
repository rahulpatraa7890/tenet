using System.Buffers;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Tenet.Agent.Generation;
using Tenet.Agent.Llm;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Generation;

// SPEC.md §7.5, §9 (C3, C4), §9.1 item 5 and DECISIONS P3-5: the generator infers a rule (C3), writes its check (C4),
// runs the validation ladder, retries with the reason at a higher effort, and closes the cluster as not_expressible
// after the last failed attempt. A scripted fake LLM (R-TEST-4), a fake check engine and parser (the real ones are
// tested in Tenet.Checks.Tests), and a real temp-file database.
public sealed partial class LlmRuleGeneratorTests : IAsyncLifetime
{
    private const string S1 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private const string S2 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    private const string S3 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a03";
    private const string Sha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string Statement = "Use the repository layer.";
    private const int MaxLines = 40;
    private const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";

    private AgentTestDatabase database = null!;
    private SqliteCorrectionStore corrections = null!;
    private SqliteClusterStore clusters = null!;
    private ScriptedChatClient llm = null!;
    private LlmCallBudget budget = null!;
    private FakeCheckEngine engine = null!;
    private FakeFixApplier fixes = null!;
    private FakeConflictChecker conflicts = null!;
    private RecordingLogger logger = null!;
    private long cluster;
    private int line;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        corrections = new SqliteCorrectionStore(database.Connections);
        clusters = new SqliteClusterStore(database.Connections);
        llm = new ScriptedChatClient();
        budget = new LlmCallBudget(50);
        engine = new FakeCheckEngine();
        fixes = new FakeFixApplier();
        conflicts = new FakeConflictChecker();
        logger = new RecordingLogger();

        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { S1, S2, S3 })
        {
            Assert.True((await sessions.AddAsync(
                new NewSession(id, AiTool.ClaudeCode, database.Redactor.Redact("claude-sonnet"), null, AgentTestDatabase.Now), Token)).IsSuccess);
        }

        Assert.True((await new SqliteCommitStore(database.Connections).AddAsync(
            new NewCommit(Sha, null, AgentTestDatabase.Now, database.Redactor.Redact("a"), database.Redactor.Redact("m"), []), Token)).Value);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §7.5: a rule that passes every step on the first attempt is returned; the cluster stays proposed until
    // its candidate is stored and decided (T3.7, T3.9).
    [Fact]
    public async Task FR07_ARuleThatPassesEveryStep_IsGenerated_OnTheFirstAttempt()
    {
        await ProposedClusterAsync(Silent(S1), Silent(S2), Chat(S3, Statement));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        var rule = generated.Value.Rule;
        Assert.NotNull(rule);
        Assert.Equal(
            ("db-via-repository", "Route files must not call the database directly.", "Keeps queries in one place.", "typescript"),
            (rule.Candidate.RuleId, rule.Candidate.Summary.Value, rule.Candidate.Rationale.Value, rule.Candidate.Language));
        Assert.Equal(["src/routes/**/*.ts"], rule.Candidate.Files.Select(file => file.Value));
        Assert.Equal("""{"pattern":"db.query"}""", rule.Candidate.CheckBody.Value);
        Assert.Equal("Move the call into a repository.", rule.Candidate.Message.Value);
        Assert.Null(rule.Candidate.Fix);
        Assert.Null(rule.Candidate.FixRejectedReason);
        Assert.Equal(("db-via-repository", "typescript", "db.query"), (rule.Check.RuleId, rule.Check.Language, rule.Check.Rule.GetProperty("pattern").GetString()));
        Assert.Equal(2, llm.Requests.Count);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // R-LLM-5: every before is hit and no after; each example runs on its own, with only the candidate's rule.
    [Fact]
    public async Task FR07_TheLadder_RunsEveryExampleOnItsOwn_WithOnlyTheCandidatesRule()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list();"), Chat(S2, Statement, before: "db.query(2);", after: null));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(["db.query(1);", "db.query(2);", "orders.list();"], engine.Snippets);
        Assert.All(engine.RuleCounts, count => Assert.Equal(1, count));
        Assert.Equal(1, engine.Validated);
    }

    // SPEC.md §9 (C3 row), DECISIONS P3-5 (d), (f): language and cluster statement, then per correction the chat
    // statement, before and after (left out when null); strong tier, effort medium, 1,024 tokens, no tools, no file path.
    [Fact]
    public async Task FR07_TheC3Request_HoldsTheLanguage_TheStatements_AndEachCorrection()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list();"), Chat(S2, "Never call db.", before: "db.query(2);", after: null));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        await Generator().GenerateAsync(cluster, Token);

        var (messages, options) = llm.Requests[0];
        Assert.Equal(PromptLoader.ForTenet().Load("C3").Text, messages[0].Text);
        Assert.Equal(
            "<data label=\"language\">\ntypescript\n</data>\n\n"
            + "<data label=\"cluster_statement\">\n" + Statement + "\n</data>\n\n"
            + "<data label=\"before_1\">\ndb.query(1);\n</data>\n\n"
            + "<data label=\"after_1\">\norders.list();\n</data>\n\n"
            + "<data label=\"statement_2\">\nNever call db.\n</data>\n\n"
            + "<data label=\"before_2\">\ndb.query(2);\n</data>",
            messages[1].Text);
        Assert.DoesNotContain("orders.ts", messages[1].Text, StringComparison.Ordinal);
        AssertOptions(options, 1024, ReasoningEffort.Medium);
    }

    // SPEC.md §9 (C4 row): C4 gets the same data, then C3's output; its first attempt runs at medium with 2,048 tokens.
    [Fact]
    public async Task FR07_TheFirstC4Request_HoldsTheDataAndC3sOutput_AtMediumEffort()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list();"));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        await Generator().GenerateAsync(cluster, Token);

        var (messages, options) = llm.Requests[1];
        Assert.Equal(PromptLoader.ForTenet().Load("C4").Text, messages[0].Text);
        Assert.Equal(
            "<data label=\"language\">\ntypescript\n</data>\n\n"
            + "<data label=\"cluster_statement\">\n" + Statement + "\n</data>\n\n"
            + "<data label=\"before_1\">\ndb.query(1);\n</data>\n\n"
            + "<data label=\"after_1\">\norders.list();\n</data>\n\n"
            + "<data label=\"rule_id\">\ndb-via-repository\n</data>\n\n"
            + "<data label=\"summary\">\nRoute files must not call the database directly.\n</data>\n\n"
            + "<data label=\"rationale\">\nKeeps queries in one place.\n</data>\n\n"
            + "<data label=\"files\">\nsrc/routes/**/*.ts\n</data>\n\n"
            + "<data label=\"message\">\nMove the call into a repository.\n</data>",
            messages[1].Text);
        AssertOptions(options, 2048, ReasoningEffort.Medium);
    }

    // SPEC.md §7.5 step 3, §9.1 item 5: a failed validation is retried with Tenet's own reason, at high effort; the
    // reason holds no example text.
    [Fact]
    public async Task FR07_AFailedValidation_IsRetried_WithTheReason_AtHighEffort()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: "orders.list();"));
        llm.Reply(C3Answer()).Reply(C4Answer("nothing.matches")).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.NotNull(generated.Value.Rule);
        Assert.Equal(3, llm.Requests.Count);
        var (messages, options) = llm.Requests[2];
        var failure = Section(messages[1].Text!, "failure");
        Assert.Contains("before_1", failure, StringComparison.Ordinal);
        Assert.DoesNotContain("db.query(1);", failure, StringComparison.Ordinal);
        Assert.Equal(Section(llm.Requests[1].Messages[1].Text!, "summary"), Section(messages[1].Text!, "summary"));
        AssertOptions(options, 2048, ReasoningEffort.High);
    }

    // DECISIONS P3-5 (f): every retry runs at high, never extra high.
    [Fact]
    public async Task FR07_EveryRetry_RunsAtHigh()
    {
        await ProposedClusterAsync(Silent(S1));
        llm.Reply(C3Answer()).Reply(C4Answer("x1")).Reply(C4Answer("x2")).Reply(C4Answer("x3")).Reply(C4Answer("db.query"));

        await Generator(maxAttempts: 4).GenerateAsync(cluster, Token);

        Assert.Equal(
            [ReasoningEffort.Medium, ReasoningEffort.Medium, ReasoningEffort.High, ReasoningEffort.High, ReasoningEffort.High],
            llm.Requests.Select(request => request.Options!.Reasoning!.Effort!.Value));
    }

    // SPEC.md §10 (FR-7 row): retries stop at the configured limit and the cluster closes as not_expressible; nothing
    // is proposed, and one log line names the attempts and the last reason, never example text.
    [Fact]
    public async Task FR07_RetriesStopAtTheLimit_AndTheClusterClosesAsNotExpressible()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);"), Silent(S2, before: "db.query(1);"), Silent(S3, before: "db.query(1);"));
        llm.Reply(C3Answer()).Reply(C4Answer("x1")).Reply(C4Answer("x2")).Reply(C4Answer("x3"));

        var generated = await Generator(maxAttempts: 3).GenerateAsync(cluster, Token);

        Assert.True(generated.Value.IsNotExpressible);
        Assert.Equal(4, llm.Requests.Count);
        var closed = await ClusterAsync();
        Assert.Equal((ClusterStatus.Closed, "not_expressible"), (closed.Status, closed.CloseReason));
        var line = Assert.Single(logger.Lines);
        Assert.Contains("3 attempt(s)", line, StringComparison.Ordinal);
        Assert.Contains("before_1", line, StringComparison.Ordinal);
        Assert.DoesNotContain("db.query(1);", line, StringComparison.Ordinal);
    }

    // SPEC.md §7.5 step 2: each step of the ladder that fails makes the attempt fail, with its own reason.
    [Theory]
    [InlineData("not yaml", "the rule object")]
    [InlineData("pattern: rejected", "ast-grep did not accept the rule object.")]
    [InlineData("pattern: orders", "after_1")]
    [InlineData("pattern: absent", "before_1")]
    public async Task FR07_EachFailingStep_FailsTheAttempt_WithItsReason(string ruleObject, string reason)
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1); orders", after: "orders.list();"));
        llm.Reply(C3Answer()).Reply(C4Text(ruleObject)).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.NotNull(generated.Value.Rule);
        Assert.Contains(reason, Section(llm.Requests[2].Messages[1].Text!, "failure"), StringComparison.Ordinal);
    }

    // Review of T3.5 (DECISIONS P3-5 d): the failure section holds only Tenet's own reason, never the engine's message.
    [Fact]
    public async Task FR07_AnEngineRejection_SendsOnlyTenetsOwnSentence()
    {
        await ProposedClusterAsync(Silent(S1));
        llm.Reply(C3Answer()).Reply(C4Answer("rejected")).Reply(C4Answer("db.query"));

        await Generator().GenerateAsync(cluster, Token);

        var failure = Section(llm.Requests[2].Messages[1].Text!, "failure");
        Assert.Equal("Attempt 1 failed: ast-grep did not accept the rule object.", failure);
        Assert.DoesNotContain(FakeCheckEngine.Message, string.Concat(llm.Requests.Select(request => request.Messages[1].Text)), StringComparison.Ordinal);
    }

    // DECISIONS P3-5 (g): a C4 output refused three times is one failed attempt with the reason "invalid output".
    [Fact]
    public async Task FR07_AC4OutputRefusedThreeTimes_IsOneFailedAttempt()
    {
        await ProposedClusterAsync(Silent(S1));
        llm.Reply(C3Answer()).Reply("{}").Reply("{}").Reply("{}").Reply(C4Answer("db.query"));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(cluster, Token);

        Assert.NotNull(generated.Value.Rule);
        Assert.Equal(5, llm.Requests.Count);
        Assert.Equal("Attempt 1 failed: " + "Invalid output", Section(llm.Requests[4].Messages[1].Text!, "failure")[.."Attempt 1 failed: Invalid output".Length]);
        Assert.Equal(ReasoningEffort.High, llm.Requests[4].Options!.Reasoning!.Effort);
    }

    // DECISIONS P3-5 (g): a C3 output refused three times closes the cluster as not_expressible; C4 is never asked.
    [Fact]
    public async Task FR07_AC3OutputRefusedThreeTimes_ClosesTheClusterAsNotExpressible()
    {
        await ProposedClusterAsync(Silent(S1));
        var otherLanguage = C3Answer(language: "python");
        llm.Reply(otherLanguage).Reply(otherLanguage).Reply(otherLanguage);

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.True(generated.Value.IsNotExpressible);
        Assert.Equal(3, llm.Requests.Count);
        Assert.Equal((ClusterStatus.Closed, "not_expressible"), ((await ClusterAsync()).Status, (await ClusterAsync()).CloseReason));
    }

    // DECISIONS P3-5 (e): C3's output is validated on its fields and its language.
    [Theory]
    [InlineData("{\"Id\":\"db-via-repository\",\"Summary\":\"s\",\"Rationale\":\"r\",\"Language\":\"typescript\",\"FilesGlobs\":[\"src/**\"],\"Message\":\"m\"}", true)]
    [InlineData("{\"Id\":\"../x\",\"Summary\":\"s\",\"Rationale\":\"r\",\"Language\":\"typescript\",\"FilesGlobs\":[\"src/**\"],\"Message\":\"m\"}", false)]
    [InlineData("{\"Id\":\"a\",\"Summary\":\"s\",\"Rationale\":\"r\",\"Language\":\"python\",\"FilesGlobs\":[\"src/**\"],\"Message\":\"m\"}", false)]
    [InlineData("{\"Id\":\"a\",\"Summary\":\"s\",\"Rationale\":\"r\",\"Language\":\"typescript\",\"FilesGlobs\":[],\"Message\":\"m\"}", false)]
    [InlineData("{\"Id\":\"a\",\"Summary\":\"\",\"Rationale\":\"r\",\"Language\":\"typescript\",\"FilesGlobs\":[\"src/**\"],\"Message\":\"m\"}", false)]
    [InlineData("{\"Id\":\"a\",\"Summary\":\"s\",\"Rationale\":\"r\",\"Language\":\"typescript\",\"FilesGlobs\":null,\"Message\":\"m\"}", false)]
    [InlineData("{\"Id\":\"a\",\"Summary\":\"s\",\"Language\":\"typescript\",\"FilesGlobs\":[\"src/**\"],\"Message\":\"m\"}", false)]
    public void FR07_C3Output_IsValidatedPerP3_5(string json, bool valid)
    {
        var output = JsonSerializer.Deserialize(json, C3OutputJsonContext.Default.C3Output)!;

        Assert.Equal(valid, C3Call.IsValid(output, "typescript", new FakeCandidateRuleParser(), database.Redactor));
    }

    // DECISIONS P3-5 (e): C4's rule object is not empty and at most 12,000 characters.
    [Theory]
    [InlineData(1, true)]
    [InlineData(12_000, true)]
    [InlineData(12_001, false)]
    [InlineData(0, false)]
    public void FR07_C4Output_IsValidatedPerP3_5(int length, bool valid)
    {
        Assert.Equal(valid, C4Call.IsValid(new C4Output(new string('a', length))));
        Assert.False(C4Call.IsValid(new C4Output("   ")));
        Assert.False(C4Call.IsValid(new C4Output(null!)));
    }

    // DECISIONS P3-5 (g), R-LLM-6: a used-up budget stops generation cleanly; the cluster stays proposed.
    [Fact]
    public async Task FR07_AUsedUpBudget_StopsGeneration_AndLeavesTheClusterProposed()
    {
        budget = new LlmCallBudget(1);
        await ProposedClusterAsync(Silent(S1));
        llm.Reply(C3Answer());

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.LlmBudgetUsedUp, generated.Error.Code);
        Assert.Single(llm.Requests);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // DECISIONS P3-5 (g): a timeout or a failed request stops generation; nothing is closed.
    [Fact]
    public async Task FR07_ATimeout_StopsGeneration_AndLeavesTheClusterProposed()
    {
        await ProposedClusterAsync(Silent(S1));
        llm.Reply(C3Answer()).Throw(new TimeoutException());

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.Timeout, generated.Error.Code);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    [Fact]
    public async Task FR07_AFailedRequest_StopsGeneration_AndLeavesTheClusterProposed()
    {
        await ProposedClusterAsync(Silent(S1));
        llm.Throw(new HttpRequestException("no route"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, generated.Error.Code);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // DECISIONS P3-5 (g): a check-engine failure other than RuleInvalid is not the rule's fault: generation stops.
    [Theory]
    [InlineData(ErrorCode.CheckEngineFailed)]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.ProcessStartFailed)]
    public async Task FR07_AnEngineFailure_StopsGeneration_AndLeavesTheClusterProposed(ErrorCode code)
    {
        await ProposedClusterAsync(Silent(S1));
        engine.RunFailure = new Error(code, "engine down");
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(code, generated.Error.Code);
        Assert.Equal(2, llm.Requests.Count);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // DECISIONS P3-5 (b): a cluster that is not proposed is not generated, and nothing is sent.
    [Fact]
    public async Task FR07_AClusterThatIsNotProposed_IsRefused_AndNothingIsSent()
    {
        await ProposedClusterAsync(Silent(S1));
        await database.ExecuteAsync($"UPDATE clusters SET status = 'open' WHERE id = {cluster};");

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.TransitionNotAllowed, generated.Error.Code);
        Assert.Empty(llm.Requests);
        Assert.Equal(ErrorCode.TransitionNotAllowed, (await Generator().GenerateAsync(cluster + 100, Token)).Error.Code);
    }

    // DECISIONS P3-5 (d): at most 10 corrections are sent, oldest first; validation uses every correction.
    [Fact]
    public async Task FR07_AtMostTenCorrectionsAreSent_ButEveryCorrectionIsValidated()
    {
        var many = Enumerable.Range(1, 11).Select(i => Silent(S1, before: "db.query(" + i + ");")).ToList();
        many.Add(Silent(S2, before: "db.exec(12);"));
        await ProposedClusterAsync([.. many]);
        llm.Reply(C3Answer()).Reply(C4Answer("db.query")).Reply(C4Answer("db."));

        var generated = await Generator().GenerateAsync(cluster, Token);

        var sent = llm.Requests[0].Messages[1].Text!;
        Assert.Contains("before_10", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("before_11", sent, StringComparison.Ordinal);
        var failure = Section(llm.Requests[2].Messages[1].Text!, "failure");
        Assert.Equal("Attempt 1 failed: The rule does not match an example not shown to you, code it must match.", failure);
        Assert.DoesNotContain("12", failure, StringComparison.Ordinal);
        Assert.Equal("""{"pattern":"db."}""", generated.Value.Rule!.Candidate.CheckBody.Value);
    }

    // Review of T3.5: the examples the model saw are checked first, so a failure names one of them when it can.
    [Fact]
    public async Task FR07_TheShownExamplesAreCheckedFirst()
    {
        var many = Enumerable.Range(1, 11).Select(i => Silent(S1, before: "db.query(" + i + ");")).ToList();
        many[2] = Silent(S1, before: "db.exec(3);");
        many.Add(Silent(S2, before: "db.exec(12);"));
        await ProposedClusterAsync([.. many]);
        llm.Reply(C3Answer()).Reply(C4Answer("db.query")).Reply(C4Answer("db."));

        await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(
            "Attempt 1 failed: The rule does not match before_3, code it must match.",
            Section(llm.Requests[2].Messages[1].Text!, "failure"));
    }

    // Review of T3.5: a hidden valid example that is hit is not named either.
    [Fact]
    public async Task FR07_AHiddenValidExampleThatIsHit_IsNotNamed()
    {
        var many = Enumerable.Range(1, 10).Select(i => Silent(S1)).ToList();
        many.Add(Silent(S2, after: "db.query(after);"));
        await ProposedClusterAsync([.. many]);
        llm.Reply(C3Answer()).Reply(C4Answer("db.query")).Reply(C4Answer("db.query(1"));

        await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(
            "Attempt 1 failed: The rule matches an example not shown to you, code it must not match.",
            Section(llm.Requests[2].Messages[1].Text!, "failure"));
    }

    // Review of T3.5 (as the T2 redaction fix): the whole text is redacted before it is cut, so a secret that straddles
    // the cut is never sent in part.
    [Fact]
    public async Task FR15_ASecretStraddlingTheCut_IsRedactedBeforeItIsCut()
    {
        await ProposedClusterAsync(Silent(S1));
        var before = new string('x', SnippetCut.MaxCharacters - 11) + " " + Key + " db.query(1);";
        await database.ExecuteAsync($"UPDATE corrections SET \"before\" = '{before}';");
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        await Generator().GenerateAsync(cluster, Token);

        var sent = Section(llm.Requests[0].Messages[1].Text!, "before_1");
        Assert.DoesNotContain(Key[..10], sent, StringComparison.Ordinal);
        Assert.StartsWith(new string('x', SnippetCut.MaxCharacters - 11) + " [REDACT", sent, StringComparison.Ordinal);
    }

    // Owner, finding 3 (DECISIONS P3-5 h): with no invalid example left, no model is asked, nothing is closed, and the
    // cluster stays proposed.
    [Fact]
    public async Task FR07_WhenEveryInvalidExampleIsTooLarge_NothingIsSent_AndTheClusterStaysProposed()
    {
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);" + new string('x', ICheckEngine.MaxSnippetBytes)));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.NoInvalidExample, generated.Error.Code);
        Assert.Empty(llm.Requests);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    [Fact]
    public async Task FR07_WhenTheClusterHasNoCorrection_NothingIsSent_AndTheClusterStaysProposed()
    {
        await ProposedClusterAsync(Silent(S1));
        await database.ExecuteAsync("UPDATE corrections SET cluster_id = NULL;");

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.NoInvalidExample, generated.Error.Code);
        Assert.Empty(llm.Requests);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // Owner, finding 4 (DECISIONS P3-5 g): an empty reply to C3 or C4 is a failed request, not invalid output: it is not
    // retried, nothing is closed and the cluster stays proposed.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task FR07_AnEmptyReply_IsAFailedRequest_AndTheClusterStaysProposed(int emptyAt)
    {
        await ProposedClusterAsync(Silent(S1));
        if (emptyAt == 1)
        {
            llm.Reply(C3Answer());
        }

        llm.Reply("  \n ");

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, generated.Error.Code);
        Assert.Equal(emptyAt + 1, llm.Requests.Count);
        Assert.Equal(ClusterStatus.Proposed, (await ClusterAsync()).Status);
    }

    // DECISIONS P2-14, P3-5 (d): before and after are cut to the line and character limits when sent; validation
    // uses the whole text.
    [Fact]
    public async Task FR07_BeforeAndAfter_AreCutWhenSent()
    {
        var manyLines = string.Join('\n', Enumerable.Range(1, 50).Select(i => "line" + i)) + "\ndb.query(1);";
        await ProposedClusterAsync(Silent(S1, before: manyLines, after: new string('x', 5000)));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        var sent = llm.Requests[0].Messages[1].Text!;
        Assert.Equal(string.Join('\n', Enumerable.Range(1, MaxLines).Select(i => "line" + i)), Section(sent, "before_1"));
        Assert.Equal(new string('x', 4000), Section(sent, "after_1"));
        Assert.NotNull(generated.Value.Rule);
    }

    // DECISIONS P3-5 (h): an example over the engine's snippet limit is left out of validation, with a log line.
    [Fact]
    public async Task FR07_AnExampleOverTheSnippetLimit_IsLeftOut_WithALogLine()
    {
        var huge = "db.query(1);" + new string('x', ICheckEngine.MaxSnippetBytes);
        await ProposedClusterAsync(Silent(S1, before: "db.query(1);", after: huge));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.NotNull(generated.Value.Rule);
        Assert.Equal(["db.query(1);"], engine.Snippets);
        Assert.Contains("after_1", Assert.Single(logger.Lines), StringComparison.Ordinal);
    }

    // DECISIONS P3-5 (h): a cluster with no valid example passes on its invalid examples alone.
    [Fact]
    public async Task FR07_AClusterWithNoValidExample_PassesOnItsInvalidExamples()
    {
        await ProposedClusterAsync(Chat(S1, Statement, after: null), Chat(S2, Statement, after: null));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.NotNull(generated.Value.Rule);
        Assert.Equal(2, engine.Snippets.Count);
    }

    // R-SEC-1, R-SEC-4: no request carries an unredacted secret, and the generated rule is redacted.
    [Fact]
    public async Task FR15_TheRequests_CarryNoUnredactedSecret_AndTheRuleIsRedacted()
    {
        await ProposedClusterAsync(Silent(S1));
        await database.ExecuteAsync($"UPDATE corrections SET \"before\" = 'key = \"{Key}\"; db.query(1);';");
        await database.ExecuteAsync($"UPDATE clusters SET rule_statement = 'Never commit {Key}';");
        llm.Reply(C3Answer(message: "Never write " + Key)).Reply(C4Answer("db.query"));

        var generated = await Generator().GenerateAsync(cluster, Token);

        Assert.All(llm.Requests, request => Assert.DoesNotContain(Key, request.Messages[1].Text!, StringComparison.Ordinal));
        Assert.Contains("[REDACTED:", llm.Requests[0].Messages[1].Text!, StringComparison.Ordinal);
        Assert.StartsWith("Never write [REDACTED:", generated.Value.Rule!.Candidate.Message.Value, StringComparison.Ordinal);
    }

    // P3-4 (g): the stored check body is the validated rule; a rule whose JSON would change under redaction fails.
    [Fact]
    public async Task FR15_ARuleThatChangesUnderRedaction_FailsTheAttempt()
    {
        await ProposedClusterAsync(Silent(S1, before: "zz db.query(1);"));
        llm.Reply(C3Answer()).Reply(C4Answer("zz")).Reply(C4Answer("db.query"));

        var generated = await Generator(redactor: new JsonOnlyRedactor(database.Redactor)).GenerateAsync(cluster, Token);

        Assert.Equal("""{"pattern":"db.query"}""", generated.Value.Rule!.Candidate.CheckBody.Value);
        Assert.Contains("redaction", Section(llm.Requests[2].Messages[1].Text!, "failure"), StringComparison.Ordinal);
    }

    // R-PAT-10, owner finding 4: the null-object client's empty reply is a failed request, so nothing is closed and the
    // cluster stays proposed. `tenet learn` must still not reach the generator with provider none (T3.7 keeps the
    // learning-off check first; SPEC.md §9; DECISIONS P2-32 (c), P3-5).
    [Fact]
    public async Task WithTheNullObjectClient_NothingIsSent_AndTheClusterStaysProposed()
    {
        await ProposedClusterAsync(Silent(S1));

        var generated = await Generator(client: new NoLlmChatClient()).GenerateAsync(cluster, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, generated.Error.Code);
        Assert.Empty(llm.Requests);
        var stored = await ClusterAsync();
        Assert.Equal((ClusterStatus.Proposed, (string?)null), (stored.Status, stored.CloseReason));
    }

    // SPEC.md §9.1 item 2: a repeated C3 input is answered from the cache.
    [Fact]
    public async Task FR07_ARepeatedRun_IsAnsweredFromTheCache()
    {
        await ProposedClusterAsync(Silent(S1));
        llm.Reply(C3Answer()).Reply(C4Answer("db.query"));
        await Generator().GenerateAsync(cluster, Token);

        var again = await Generator().GenerateAsync(cluster, Token);

        Assert.NotNull(again.Value.Rule);
        Assert.Equal(2, llm.Requests.Count);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static void AssertOptions(ChatOptions? options, int maxTokens, ReasoningEffort effort)
    {
        Assert.NotNull(options);
        Assert.True(options.Tools is null || options.Tools.Count == 0);
        Assert.Equal(maxTokens, options.MaxOutputTokens);
        Assert.Equal(effort, options.Reasoning?.Effort);
    }

    private static string Section(string text, string label)
    {
        var start = "<data label=\"" + label + "\">\n";
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, "no section " + label);
        from += start.Length;
        return text[from..text.IndexOf("\n</data>", from, StringComparison.Ordinal)];
    }

    private static string C3Answer(string language = "typescript", string message = "Move the call into a repository.") =>
        "{\"Id\":\"db-via-repository\",\"Summary\":\"Route files must not call the database directly.\","
        + "\"Rationale\":\"Keeps queries in one place.\",\"Language\":\"" + language + "\","
        + "\"FilesGlobs\":[\"src/routes/**/*.ts\"],\"Message\":\"" + message + "\"}";

    private static string C4Answer(string pattern) => C4Text("pattern: " + pattern);

    private static string C4Text(string ruleObject) => "{\"RuleObject\":\"" + ruleObject + "\"}";

    private LlmRuleGenerator Generator(int maxAttempts = 3, IChatClient? client = null, IRedactor? redactor = null)
    {
        var tier = new LlmTierClient("strong-model", new BudgetedChatClient(client ?? llm, budget));
        var runner = new LlmCallRunner(
            new LlmClients(new LlmTierClient("small-model", tier.Client), tier, SendsEffort: true),
            PromptLoader.ForTenet(), database.Results, database.Usage, database.Redactor, database.Clock);
        var parser = new FakeCandidateRuleParser();
        return new LlmRuleGenerator(
            corrections,
            clusters,
            runner,
            new RuleValidationLadder(parser, engine),
            new FixValidator(parser, fixes, engine, conflicts, database.Redactor),
            parser,
            redactor ?? database.Redactor,
            logger,
            maxAttempts,
            MaxLines);
    }

    private async Task<Cluster> ClusterAsync() => (await clusters.GetAsync(cluster, Token)).Value!;

    // Stores the corrections, puts them in one cluster with the statement, and makes it proposed.
    private async Task ProposedClusterAsync(params NewCorrection[] stored)
    {
        var ids = new List<long>();
        foreach (var correction in stored)
        {
            Assert.True((await corrections.AddAsync(correction, Token)).Value);
            ids.Add((await corrections.GetAsync(correction.Evidence, Token)).Value!.Id);
        }

        cluster = (await clusters.AddAsync(new NewCluster(database.Redactor.Redact(Statement), AgentTestDatabase.Now), ids[0], Token)).Value!.Value;
        foreach (var id in ids.Skip(1))
        {
            Assert.NotEqual(ClusterJoin.NotJoined, (await clusters.AddCorrectionAsync(cluster, id, database.Redactor.Redact(Statement), 100, Token)).Value);
        }

        await database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id = {cluster};");
    }

    private NewCorrection Silent(string session, string before = "db.query(1);", string after = "orders.list();") => new(
        EvidenceRef.ForSilentGit(Sha, session, 128, 2, line++),
        Redact("claude-sonnet"),
        Redact("src/routes/orders.ts"),
        Redact("typescript"),
        AgentTestDatabase.Now,
        Redact(before),
        Redact(after),
        null);

    private NewCorrection Chat(string session, string statement, string before = "db.query(1);", string? after = "orders.list();") => new(
        EvidenceRef.ForChat(session, line++, 0),
        Redact("claude-sonnet"),
        Redact("src/routes/orders.ts"),
        Redact("typescript"),
        AgentTestDatabase.Now,
        Redact(before),
        after is null ? null : Redact(after),
        Redact(statement));

    private Redacted<string> Redact(string text) => database.Redactor.Redact(text);

    // The real redactor, which also treats the JSON text {"pattern":"zz"} as a secret: a rule whose YAML form passes
    // redaction unchanged but whose JSON form does not.
    private sealed class JsonOnlyRedactor(IRedactor inner) : IRedactor
    {
        public Redacted<string> Redact(string text) =>
            inner.Redact(text.Replace("{\"pattern\":\"zz\"}", "{\"pattern\":\"[REDACTED:extra]\"}", StringComparison.Ordinal));
    }

    // A stand-in for CandidateRuleParser (tested in Tenet.Checks.Tests): the id must be a rule id, the text fields and
    // globs not empty, and the rule object `pattern: <text>`.
    private sealed class FakeCandidateRuleParser : ICandidateRuleParser
    {
        private const string Prefix = "pattern: ";

        public Result<RuleCheck> Parse(CandidateRuleText candidate)
        {
            if (!RuleId.IsValid(candidate.RuleId) || candidate.Summary.Length == 0 || candidate.Message.Length == 0 || candidate.Files.Count == 0)
            {
                return Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: a field breaks SPEC.md §5.3."));
            }

            if (candidate.Fix is { Length: 0 or > 2000 })
            {
                return Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: 'fix' must be 1 to 2000 characters."));
            }

            if (!candidate.RuleYaml.StartsWith(Prefix, StringComparison.Ordinal))
            {
                return Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: the rule object must be a mapping."));
            }

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("pattern", candidate.RuleYaml[Prefix.Length..]);
                writer.WriteEndObject();
            }

            using var document = JsonDocument.Parse(buffer.WrittenMemory);
            return Result<RuleCheck>.Success(new RuleCheck(candidate.RuleId, candidate.Language, candidate.Files, document.RootElement.Clone()));
        }
    }

    // Hits a snippet when it contains the rule's pattern text; refuses the pattern "rejected" as ast-grep would.
    private sealed class FakeCheckEngine : ICheckEngine
    {
        public const string Message = "ENGINE-OWN-TEXT: Cannot parse rule.";

        public string Name => "ast-grep";

        public Error? RunFailure { get; set; }

        public List<string> Snippets { get; } = [];

        public List<int> RuleCounts { get; } = [];

        public int Validated { get; private set; }

        public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            Validated++;
            return Task.FromResult(Pattern(rule) == "rejected"
                ? Result.Failure(new Error(ErrorCode.RuleInvalid, Message))
                : Result.Success());
        }

        public Task<Result<IReadOnlyList<Hit>>> RunAsync(
            IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Generation runs rules on snippets only.");

        public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken)
        {
            if (RunFailure is { } failure)
            {
                return Task.FromResult(Result<IReadOnlyList<Hit>>.Failure(failure));
            }

            // The fix validation's parse check: a rule of kind ERROR, which hits code holding "SYNTAX-ERROR".
            if (rules[0].Rule.TryGetProperty("kind", out var kind))
            {
                ParseChecks++;
                (ParseLanguage, ParseKind) = (rules[0].Language, kind.GetString());
                IReadOnlyList<Hit> errors = snippet.Contains("SYNTAX-ERROR", StringComparison.Ordinal) ? [new Hit(rules[0].RuleId, "", 1)] : [];
                return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(errors));
            }

            Snippets.Add(snippet);
            RuleCounts.Add(rules.Count);
            IReadOnlyList<Hit> hits = snippet.Contains(Pattern(rules[0]), StringComparison.Ordinal) ? [new Hit(rules[0].RuleId, "", 1)] : [];
            return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(hits));
        }

        public int ParseChecks { get; private set; }

        public string? ParseLanguage { get; private set; }

        public string? ParseKind { get; private set; }

        private static string Pattern(RuleCheck rule) => rule.Rule.GetProperty("pattern").GetString()!;
    }

    private sealed class RecordingLogger : ILogger<LlmRuleGenerator>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}

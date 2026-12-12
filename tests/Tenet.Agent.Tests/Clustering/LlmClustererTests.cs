using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Tenet.Agent.Clustering;
using Tenet.Agent.Llm;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Corrections;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Clustering;

// SPEC.md §7.4 and §9 (C2), DECISIONS P2-20, P2-31: the clusterer asks the small model for a statement and a cluster,
// stores the assignment, and proposes a cluster when its independent size reaches the threshold. A scripted fake LLM
// (R-TEST-4) and a real temp-file database; corrections are put in the store directly.
public sealed class LlmClustererTests : IAsyncLifetime
{
    private const string S1 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private const string S2 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    private const string S3 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a03";
    private const string Sha1 = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string Sha2 = "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string Sha3 = "c1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string SmallModel = "small-model";
    private const int Threshold = 3;
    private const int MaxLines = 40;

    private AgentTestDatabase database = null!;
    private SqliteCorrectionStore corrections = null!;
    private SqliteClusterStore clusters = null!;
    private ScriptedChatClient llm = null!;
    private LlmCallBudget budget = null!;
    private RecordingLogger logger = null!;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        corrections = new SqliteCorrectionStore(database.Connections);
        clusters = new SqliteClusterStore(database.Connections);
        llm = new ScriptedChatClient();
        budget = new LlmCallBudget(50);
        logger = new RecordingLogger();

        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { S1, S2, S3 })
        {
            Assert.True((await sessions.AddAsync(
                new NewSession(id, AiTool.ClaudeCode, database.Redactor.Redact("claude-sonnet"), null, AgentTestDatabase.Now), Token)).IsSuccess);
        }

        var commits = new SqliteCommitStore(database.Connections);
        foreach (var sha in new[] { Sha1, Sha2, Sha3 })
        {
            Assert.True((await commits.AddAsync(
                new NewCommit(sha, null, AgentTestDatabase.Now, database.Redactor.Redact("a"), database.Redactor.Redact("m"), []), Token)).Value);
        }
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §10 (FR-5, FR-6 row): three matching corrections from three sessions form one cluster and trigger one
    // proposal.
    [Fact]
    public async Task FR06_ThreeMatchingCorrectionsFromThreeSessions_FormOneCluster_AndTriggerOneProposal()
    {
        await StoreSilentAsync(S1, Sha1);
        await StoreSilentAsync(S2, Sha2);
        await StoreChatAsync(S3, 0, "Use the repository layer.");
        llm.Reply(Answer("Use the repository layer.", null)).Reply(Answer("Use the repository layer.", 1)).Reply(Answer("Use the repository.", 1));

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(Clustered: 3, Proposed: 1, Refused: 0, BudgetUsedUp: false), run.Value);
        var cluster = Assert.Single(await ClustersAsync());
        Assert.Equal((ClusterStatus.Proposed, 3), (cluster.Status, cluster.IndependentSize));
    }

    // SPEC.md §10: three corrections from one session, also from three commits of that session's AI edits, do not.
    [Fact]
    public async Task FR06_ThreeCorrectionsFromOneSession_InThreeCommits_DoNotTriggerAProposal()
    {
        await StoreSilentAsync(S1, Sha1);
        await StoreSilentAsync(S1, Sha2);
        await StoreSilentAsync(S1, Sha3);
        llm.Reply(Answer("Use the repository layer.", null)).Reply(Answer("r", 1)).Reply(Answer("r", 1));

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(3, 0, 0, false), run.Value);
        var cluster = Assert.Single(await ClustersAsync());
        Assert.Equal((ClusterStatus.Open, 1), (cluster.Status, cluster.IndependentSize));
    }

    // SPEC.md §10: two independent corrections do not reach the default threshold of three.
    [Fact]
    public async Task FR06_TwoCorrections_DoNotTriggerAProposal()
    {
        await StoreSilentAsync(S1, Sha1);
        await StoreSilentAsync(S2, Sha2);
        llm.Reply(Answer("Use the repository layer.", null)).Reply(Answer("r", 1));

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(2, 0, 0, false), run.Value);
        Assert.Equal((ClusterStatus.Open, 2), (await ClustersAsync()).Select(c => (c.Status, c.IndependentSize)).Single());
    }

    // DECISIONS P2-20: a correction that joins a proposed cluster raises its size but does not start a second proposal.
    [Fact]
    public async Task FR06_ACorrectionJoiningAProposedCluster_DoesNotProposeItAgain()
    {
        await StoreSilentAsync(S1, Sha1);
        await StoreSilentAsync(S2, Sha2);
        await StoreSilentAsync(S3, Sha3);
        await StoreChatAsync(S3, 10, "Use the repository layer.");
        llm.Reply(Answer("r", null)).Reply(Answer("r", 1)).Reply(Answer("r", 1)).Reply(Answer("r", 1));

        var run = await Clusterer(threshold: 2).AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(4, 1, 0, false), run.Value);
        Assert.Equal((ClusterStatus.Proposed, 3), (await ClustersAsync()).Select(c => (c.Status, c.IndependentSize)).Single());
    }

    // DECISIONS P2-31 (c): a new cluster takes the correction's own statement: C2's for a silent correction, which the
    // correction also takes; C1's for a chat correction, which keeps it.
    [Fact]
    public async Task FR06_ANewCluster_TakesTheCorrectionsOwnStatement()
    {
        var silent = await StoreSilentAsync(S1, Sha1, language: "typescript");
        var chat = await StoreChatAsync(S2, 0, "From C1.", language: "python");
        llm.Reply(Answer("  From C2.  ", null)).Reply(Answer("From C2 for chat.", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(["From C2.", "From C1."], (await ClustersAsync()).OrderBy(c => c.Id).Select(c => c.RuleStatement));
        Assert.Equal("From C2.", (await corrections.GetAsync(silent, Token)).Value!.RuleStatement);
        Assert.Equal("From C1.", (await corrections.GetAsync(chat, Token)).Value!.RuleStatement);
    }

    // SPEC.md §7.4, §9 (C2 row), DECISIONS P2-31 (b), (e): the request holds the shown clusters first (the stable part),
    // then the chat correction's C1 statement, its before and its after; no file path and no language.
    [Fact]
    public async Task FR06_TheRequest_HoldsTheClustersOfTheLanguage_TheStatement_BeforeAndAfter()
    {
        await StoreSilentAsync(S1, Sha1, language: "python", before: "cursor.execute(sql)");
        await StoreSilentAsync(S1, Sha2);
        await StoreChatAsync(S2, 0, "Use the repository layer.", before: "db.query(1);", after: "orders.list();");
        llm.Reply(Answer("No raw SQL in Python.", null)).Reply(Answer("Use the repository layer.", null)).Reply(Answer("r", 2));

        await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(3, llm.Requests.Count);
        var (messages, options) = llm.Requests[2];
        Assert.Equal(
            "<data label=\"clusters\">\n2: Use the repository layer.\n</data>\n\n"
            + "<data label=\"statement\">\nUse the repository layer.\n</data>\n\n"
            + "<data label=\"before\">\ndb.query(1);\n</data>\n\n"
            + "<data label=\"after\">\norders.list();\n</data>",
            messages[1].Text);
        Assert.Equal(PromptLoader.ForTenet().Load("C2").Text, messages[0].Text);
        Assert.DoesNotContain("orders.ts", messages[1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("typescript", messages[1].Text, StringComparison.Ordinal);
        Assert.NotNull(options);
        Assert.True(options.Tools is null || options.Tools.Count == 0);
        Assert.Equal(512, options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Low, options.Reasoning?.Effort);
    }

    // SPEC.md §7.3 (chat correction with no later AI edit): the after section is left out.
    [Fact]
    public async Task FR06_AChatCorrectionWithNoAfter_SendsNoAfterSection()
    {
        await StoreChatAsync(S1, 0, "Use the repository layer.", before: "db.query(1);", after: null);
        llm.Reply(Answer("r", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(
            "<data label=\"clusters\">\n\n</data>\n\n<data label=\"statement\">\nUse the repository layer.\n</data>\n\n<data label=\"before\">\ndb.query(1);\n</data>",
            Assert.Single(llm.Requests).Messages[1].Text);
    }

    // DECISIONS P2-14, P2-31 (e): before and after are cut to the first learning.max_correction_lines lines and 4,000
    // characters, for silent corrections too.
    [Fact]
    public async Task FR06_BeforeAndAfter_AreCutToTheLineAndCharacterLimits()
    {
        var manyLines = string.Join('\n', Enumerable.Range(1, 50).Select(i => "line" + i));
        var longLine = new string('x', 5000);
        await StoreSilentAsync(S1, Sha1, before: manyLines, after: longLine);
        llm.Reply(Answer("r", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        var text = Assert.Single(llm.Requests).Messages[1].Text!;
        Assert.Contains("<data label=\"before\">\n" + string.Join('\n', Enumerable.Range(1, MaxLines).Select(i => "line" + i)) + "\n</data>", text, StringComparison.Ordinal);
        Assert.Contains("<data label=\"after\">\n" + new string('x', 4000) + "\n</data>", text, StringComparison.Ordinal);
    }

    // R-SEC-1, R-SEC-4: the request carries no unredacted secret, even when the stored text holds one.
    [Fact]
    public async Task FR15_TheRequest_CarriesNoUnredactedSecret()
    {
        const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";
        var id = await StoreSilentAsync(S1, Sha1);
        await database.ExecuteAsync($"UPDATE corrections SET \"before\" = 'key = \"{Key}\"' WHERE evidence_ref = '{id.Value}';");
        llm.Reply(Answer("r", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        var text = Assert.Single(llm.Requests).Messages[1].Text!;
        Assert.DoesNotContain(Key, text, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", text, StringComparison.Ordinal);
    }

    // R-SEC-1, R-SEC-3, R-SEC-4: before and after are redacted again before they are cut, so a secret the stored text
    // still holds (for example one only a later redaction.extra_patterns entry matches) is replaced whole when it
    // crosses the 4,000-character cut, and no prefix of it reaches the request.
    [Fact]
    public async Task FR15_ASecretAcrossTheCut_IsRedactedWhole_AndNoFragmentIsSent()
    {
        const string Secret = "ghp_ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var text = new string('x', SnippetCut.MaxCharacters - 11) + " " + Secret;
        var id = await StoreSilentAsync(S1, Sha1);
        await database.ExecuteAsync($"UPDATE corrections SET \"before\" = '{text}', \"after\" = '{text}' WHERE evidence_ref = '{id.Value}';");
        llm.Reply(Answer("r", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        var sent = Assert.Single(llm.Requests).Messages[1].Text!;
        Assert.DoesNotContain("ghp_", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("ABCDEF", sent, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", sent, StringComparison.Ordinal);
    }

    // DECISIONS P2-31 (d): the statement and cluster id rules of C2's output.
    [Theory]
    [InlineData("Use the repository layer.", null, true)]
    [InlineData("Use the repository layer.", 7L, true)]
    [InlineData("Use the repository layer.", 8L, false)]
    [InlineData("", null, false)]
    [InlineData("   ", null, false)]
    [InlineData(null, null, false)]
    [InlineData("first line\nsecond line", null, false)]
    [InlineData("first line\rsecond line", null, false)]
    [InlineData("first line\u2028second line", null, false)]
    public void FR06_C2Output_IsValidatedPerP2_31(string? statement, long? clusterId, bool valid)
    {
        Assert.Equal(valid, C2Call.IsValid(new C2Output(statement!, clusterId), new HashSet<long> { 7 }, database.Redactor));
    }

    [Fact]
    public void FR06_C2Output_StatementOfAtMost200Characters_IsValid()
    {
        Assert.True(C2Call.IsValid(new C2Output(new string('a', 200), null), new HashSet<long>(), database.Redactor));
        Assert.False(C2Call.IsValid(new C2Output(new string('a', 201), null), new HashSet<long>(), database.Redactor));
    }

    // Review of T2.7: the 200-character limit holds for the statement as stored, after redaction and trimming, even
    // when redaction makes it longer.
    [Fact]
    public void FR06_C2Output_TheLimitHolds_OnTheRedactedStatement()
    {
        const string Secret = "password = \"ab\"";
        var statement = new string('a', 200 - Secret.Length - 1) + " " + Secret;
        Assert.Equal(200, statement.Length);
        Assert.True(database.Redactor.Redact(statement).Value.Length > 200, "precondition: redaction makes the statement longer");

        Assert.False(C2Call.IsValid(new C2Output(statement, null), new HashSet<long>(), database.Redactor));
    }

    // Review of T2.7: a statement with a secret is stored redacted, trimmed and within the limit.
    [Fact]
    public async Task FR06_AStatementWithASecret_IsStoredRedacted_WithinTheLimit()
    {
        const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";
        var silent = await StoreSilentAsync(S1, Sha1);
        llm.Reply(Answer(" Never commit " + Key + " ", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        var stored = (await corrections.GetAsync(silent, Token)).Value!.RuleStatement!;
        Assert.DoesNotContain(Key, stored, StringComparison.Ordinal);
        Assert.StartsWith("Never commit [REDACTED:", stored, StringComparison.Ordinal);
        Assert.True(stored.Length <= C2Call.MaxStatementLength);
        Assert.Equal(stored, Assert.Single(await ClustersAsync()).RuleStatement);
    }

    // Review of T2.7: a threshold below learning.cluster_threshold's minimum of 2 would leave a cluster of one open at
    // the threshold, because a new cluster is never proposed.
    [Fact]
    public void FR06_AThresholdBelowTwo_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Clusterer(threshold: 1));
    }

    // DECISIONS P2-31 (a): an output refused three times is logged without its text, the correction stays
    // unclustered, and the run goes on with the next correction.
    [Fact]
    public async Task FR06_ARefusedOutput_LeavesTheCorrectionUnclustered_AndTheRunGoesOn()
    {
        var refused = await StoreSilentAsync(S1, Sha1);
        var next = await StoreSilentAsync(S2, Sha2);
        const string NotShown = "{\"RuleStatement\":\"secret plan\",\"ClusterId\":99}";
        llm.Reply(NotShown).Reply(NotShown).Reply(NotShown).Reply(Answer("r", null));

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(1, 0, 1, false), run.Value);
        Assert.Null((await corrections.GetAsync(refused, Token)).Value!.ClusterId);
        Assert.NotNull((await corrections.GetAsync(next, Token)).Value!.ClusterId);
        var line = Assert.Single(logger.Lines);
        Assert.DoesNotContain("secret plan", line, StringComparison.Ordinal);
    }

    // DECISIONS P2-31 (a), R-LLM-6: a used-up budget ends the run cleanly; the rest stays unclustered.
    [Fact]
    public async Task FR06_AUsedUpBudget_StopsTheRunCleanly()
    {
        budget = new LlmCallBudget(1);
        await StoreSilentAsync(S1, Sha1);
        var second = await StoreSilentAsync(S2, Sha2);
        llm.Reply(Answer("r", null));

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(1, 0, 0, true), run.Value);
        Assert.Single(llm.Requests);
        Assert.Null((await corrections.GetAsync(second, Token)).Value!.ClusterId);
    }

    // DECISIONS P2-31 (a): a timeout stops the run as a failure; nothing more is asked.
    [Fact]
    public async Task FR06_ATimeout_StopsTheRun()
    {
        await StoreSilentAsync(S1, Sha1);
        await StoreSilentAsync(S2, Sha2);
        llm.Throw(new TimeoutException());

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.False(run.IsSuccess);
        Assert.Equal(ErrorCode.Timeout, run.Error.Code);
        Assert.Single(llm.Requests);
        Assert.Empty(await ClustersAsync());
    }

    // DECISIONS P2-31 (a): a failed request stops the run as a failure.
    [Fact]
    public async Task FR06_AFailedRequest_StopsTheRun()
    {
        await StoreSilentAsync(S1, Sha1);
        await StoreSilentAsync(S2, Sha2);
        llm.Throw(new HttpRequestException("no route"));

        var run = await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, run.Error.Code);
        Assert.Single(llm.Requests);
    }

    // R-PAT-10: the null-object client sends nothing, so nothing is clustered. `tenet learn` never reaches the clusterer
    // with provider none: it reports that learning is off first (SPEC.md §9; DECISIONS P2-32 (c)), so the clusterer's
    // count of refused corrections here is never reported as a failed run.
    [Fact]
    public async Task WithTheNullObjectClient_NothingIsSent_AndNothingIsClustered()
    {
        await StoreSilentAsync(S1, Sha1);

        var run = await Clusterer(client: new NoLlmChatClient()).AssignUnclusteredAsync(Token);

        Assert.Equal(new ClusteringRun(0, 0, 1, false), run.Value);
        Assert.Empty(await ClustersAsync());
    }

    // SPEC.md §9.1 item 2: a repeated input is answered from the cache.
    [Fact]
    public async Task FR06_TheSameCorrectionAndClusters_AreAnsweredFromTheCache()
    {
        var first = await StoreSilentAsync(S1, Sha1, language: "python");
        var second = await StoreSilentAsync(S2, Sha2, language: "go");
        llm.Reply(Answer("r", null));

        await Clusterer().AssignUnclusteredAsync(Token);

        Assert.Single(llm.Requests);
        Assert.NotNull((await corrections.GetAsync(first, Token)).Value!.ClusterId);
        Assert.NotNull((await corrections.GetAsync(second, Token)).Value!.ClusterId);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Answer(string statement, long? clusterId) =>
        "{\"RuleStatement\":\"" + statement + "\",\"ClusterId\":" + (clusterId is { } id ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null") + "}";

    private LlmClusterer Clusterer(int threshold = Threshold, IChatClient? client = null)
    {
        var tier = new LlmTierClient(SmallModel, new BudgetedChatClient(client ?? llm, budget));
        var runner = new LlmCallRunner(
            new LlmClients(tier, new LlmTierClient("strong-model", tier.Client), SendsEffort: true),
            PromptLoader.ForTenet(), database.Results, database.Usage, database.Redactor, database.Clock);
        return new LlmClusterer(corrections, clusters, runner, database.Redactor, database.Clock, logger, threshold, MaxLines);
    }

    private async Task<EvidenceRef> StoreSilentAsync(
        string session, string sha, string language = "typescript", string before = "db.query(1);", string after = "orders.list();")
    {
        var evidence = EvidenceRef.ForSilentGit(sha, session, 128, 2, 0);
        Assert.True((await corrections.AddAsync(
            new NewCorrection(
                evidence, Redact("claude-sonnet"), Redact("src/routes/orders.ts"), Redact(language), AgentTestDatabase.Now,
                Redact(before), Redact(after), null),
            Token)).Value);
        return evidence;
    }

    private async Task<EvidenceRef> StoreChatAsync(
        string session, long lineOffset, string statement, string language = "typescript", string before = "db.query(1);", string? after = "orders.list();")
    {
        var evidence = EvidenceRef.ForChat(session, lineOffset, 0);
        Assert.True((await corrections.AddAsync(
            new NewCorrection(
                evidence, Redact("claude-sonnet"), Redact("src/routes/orders.ts"), Redact(language), AgentTestDatabase.Now,
                Redact(before), after is null ? null : Redact(after), Redact(statement)),
            Token)).Value);
        return evidence;
    }

    private Tenet.Core.Redaction.Redacted<string> Redact(string text) => database.Redactor.Redact(text);

    private async Task<IReadOnlyList<Cluster>> ClustersAsync()
    {
        var found = new List<Cluster>();
        foreach (var language in new[] { "typescript", "python", "go" })
        {
            found.AddRange((await clusters.ListForClusteringAsync(Redact(language), Token)).Value);
        }

        return found;
    }

    private sealed class RecordingLogger : ILogger<LlmClusterer>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}

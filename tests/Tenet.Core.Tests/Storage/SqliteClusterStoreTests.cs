using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IClusterStore (SPEC.md §6, §7.4; ARCHITECTURE.md §5 clusters) against a real temp-file database.
public sealed class SqliteClusterStoreTests : IAsyncLifetime
{
    // learning.cluster_threshold's default (SPEC.md §5.2); the tests that use it reach at most two sessions.
    private const int Threshold = 3;

    private static readonly DateTimeOffset Created = new(2026, 12, 10, 11, 0, 0, TimeSpan.Zero);

    private CorrectionStoreFixture fixture = null!;

    public async ValueTask InitializeAsync() => fixture = await CorrectionStoreFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    private SqliteClusterStore Store => fixture.Clusters;

    private StoreDatabase Database => fixture.Database;

    [Fact]
    public async Task FR06_Add_StartsAnOpenClusterOfOneWithTheCorrectionsLanguage()
    {
        var correction = await fixture.StoreAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 0, language: "python"));

        var id = (await Store.AddAsync(NewCluster("Use the repository layer."), correction, Token)).Value;

        Assert.NotNull(id);
        var cluster = (await Store.GetAsync(id.Value, Token)).Value;
        Assert.NotNull(cluster);
        Assert.Equal(
            (id.Value, "Use the repository layer.", "python", ClusterStatus.Open, (string?)null, 1, Created),
            (cluster.Id, cluster.RuleStatement, cluster.Language, cluster.Status, cluster.CloseReason, cluster.IndependentSize, cluster.CreatedAt));
        Assert.Equal(id, await ClusterOf(correction));
    }

    // SPEC.md §7.4: a silent correction gets its rule statement from C2 when it is clustered.
    [Fact]
    public async Task FR06_Add_GivesASilentCorrectionTheClustersStatement()
    {
        var correction = await fixture.StoreAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 0));

        await Store.AddAsync(NewCluster("Use the repository layer."), correction, Token);

        Assert.Equal("Use the repository layer.", await StatementOf(correction));
    }

    // SPEC.md §7.4: a chat correction keeps the statement C1 gave it.
    [Fact]
    public async Task FR06_Add_KeepsAChatCorrectionsOwnStatement()
    {
        var correction = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0, ruleStatement: "From C1."));

        await Store.AddAsync(NewCluster("From C2."), correction, Token);

        Assert.Equal("From C1.", await StatementOf(correction));
    }

    [Fact]
    public async Task Add_ForACorrectionAlreadyInACluster_CreatesNothing()
    {
        var correction = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0));
        await Store.AddAsync(NewCluster("first"), correction, Token);

        var second = await Store.AddAsync(NewCluster("second"), correction, Token);

        Assert.True(second.IsSuccess);
        Assert.Null(second.Value);
        Assert.Equal(1L, await Database.ScalarAsync("SELECT COUNT(*) FROM clusters;"));
    }

    [Fact]
    public async Task Add_ForAnUnknownCorrection_CreatesNothing()
    {
        var added = await Store.AddAsync(NewCluster("r"), 42, Token);

        Assert.True(added.IsSuccess);
        Assert.Null(added.Value);
        Assert.Equal(0L, await Database.ScalarAsync("SELECT COUNT(*) FROM clusters;"));
    }

    // SPEC.md §7.4 and DECISIONS P2-4: corrections count as independent only when they come from different sessions.
    [Fact]
    public async Task FR06_CorrectionsFromDifferentSessions_AreIndependent()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        var other = await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0));

        var added = await Store.AddCorrectionAsync(cluster, other, Database.Redact("r"), Threshold, Token);

        Assert.Equal(ClusterJoin.Joined, added.Value);
        Assert.Equal(2, await SizeOf(cluster));
        Assert.Equal(cluster, await ClusterOf(other));
    }

    // SPEC.md §7.4: three edits in one sitting count as one.
    [Fact]
    public async Task FR06_ThreeCorrectionsFromOneSession_CountOnce()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));

        foreach (var offset in new long[] { 100, 200 })
        {
            Assert.Equal(ClusterJoin.Joined, (await Store.AddCorrectionAsync(
                cluster, await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, offset)), Database.Redact("r"), Threshold, Token)).Value);
        }

        Assert.Equal(1, await SizeOf(cluster));
        Assert.Equal(3L, await Database.ScalarAsync("SELECT COUNT(*) FROM corrections WHERE cluster_id IS NOT NULL;"));
    }

    // DECISIONS P2-4: silent corrections whose AI edits came from session S count once, together with S's chat
    // corrections, even when they come from different commits.
    [Fact]
    public async Task FR06_SilentCorrectionsFromDifferentCommitsOfOneSession_CountOnceWithItsChatCorrection()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));

        await Store.AddCorrectionAsync(cluster, await fixture.StoreAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 0)), Database.Redact("r"), Threshold, Token);
        await Store.AddCorrectionAsync(cluster, await fixture.StoreAsync(fixture.Silent(TestKeys.Session1, TestKeys.OtherSha, 0)), Database.Redact("r"), Threshold, Token);

        Assert.Equal(1, await SizeOf(cluster));

        await Store.AddCorrectionAsync(cluster, await fixture.StoreAsync(fixture.Silent(TestKeys.Session2, TestKeys.OtherSha, 1)), Database.Redact("r"), Threshold, Token);

        Assert.Equal(2, await SizeOf(cluster));
    }

    [Fact]
    public async Task FR06_AddCorrection_GivesASilentCorrectionTheStatementAndKeepsAChatOne()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        var silent = await fixture.StoreAsync(fixture.Silent(TestKeys.Session2, TestKeys.Sha, 0));
        var chat = await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0, ruleStatement: "From C1."));

        await Store.AddCorrectionAsync(cluster, silent, Database.Redact("From C2."), Threshold, Token);
        await Store.AddCorrectionAsync(cluster, chat, Database.Redact("From C2."), Threshold, Token);

        Assert.Equal(("From C2.", "From C1."), (await StatementOf(silent), await StatementOf(chat)));
    }

    // DECISIONS P2-20: a correction may join a proposed cluster; that raises its size.
    [Fact]
    public async Task FR06_AddCorrection_ToAProposedCluster_RaisesItsSize()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id = {cluster};");

        var added = await Store.AddCorrectionAsync(cluster, await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0)), Database.Redact("r"), Threshold, Token);

        Assert.Equal(ClusterJoin.Joined, added.Value);
        Assert.Equal(2, await SizeOf(cluster));
        Assert.Equal(ClusterStatus.Proposed, (await Store.GetAsync(cluster, Token)).Value!.Status);
    }

    [Fact]
    public async Task FR06_AddCorrection_ToAClosedCluster_ChangesNothing()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'closed', close_reason = 'no rule' WHERE id = {cluster};");
        var other = await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0));

        var added = await Store.AddCorrectionAsync(cluster, other, Database.Redact("r"), Threshold, Token);

        Assert.True(added.IsSuccess);
        Assert.Equal(ClusterJoin.NotJoined, added.Value);
        Assert.Null(await ClusterOf(other));
        Assert.Equal(1, await SizeOf(cluster));
    }

    // SPEC.md §7.4: C2 is shown only clusters of the correction's language.
    [Fact]
    public async Task FR06_AddCorrection_OfAnotherLanguage_ChangesNothing()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        var python = await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0, language: "python"));

        var added = await Store.AddCorrectionAsync(cluster, python, Database.Redact("r"), Threshold, Token);

        Assert.Equal(ClusterJoin.NotJoined, added.Value);
        Assert.Null(await ClusterOf(python));
    }

    [Fact]
    public async Task AddCorrection_AlreadyInACluster_ChangesNothing()
    {
        var first = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        var moved = await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0));
        var second = await ClusterWith(moved);

        var added = await Store.AddCorrectionAsync(first, moved, Database.Redact("r"), Threshold, Token);

        Assert.Equal(ClusterJoin.NotJoined, added.Value);
        Assert.Equal(second, await ClusterOf(moved));
        Assert.Equal((1, 1), (await SizeOf(first), await SizeOf(second)));
    }

    [Fact]
    public async Task AddCorrection_WithAnUnknownClusterOrCorrection_ChangesNothing()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        var other = await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0));

        Assert.Equal(ClusterJoin.NotJoined, (await Store.AddCorrectionAsync(cluster + 1, other, Database.Redact("r"), Threshold, Token)).Value);
        Assert.Equal(ClusterJoin.NotJoined, (await Store.AddCorrectionAsync(cluster, other + 1, Database.Redact("r"), Threshold, Token)).Value);
        Assert.Null(await ClusterOf(other));
    }

    // SPEC.md §7.4, R-PAT-8: when the independent size reaches the threshold, the cluster becomes proposed in the same
    // transaction that adds the correction, so a stopped run never leaves a cluster open at the threshold.
    [Fact]
    public async Task FR06_AddCorrection_ThatReachesTheThreshold_ProposesTheCluster()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));

        var added = await Store.AddCorrectionAsync(
            cluster, await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0)), Database.Redact("r"), proposalThreshold: 2, Token);

        Assert.Equal(ClusterJoin.JoinedAndProposed, added.Value);
        var stored = (await Store.GetAsync(cluster, Token)).Value!;
        Assert.Equal((ClusterStatus.Proposed, 2), (stored.Status, stored.IndependentSize));
    }

    [Fact]
    public async Task FR06_AddCorrection_BelowTheThreshold_LeavesTheClusterOpen()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));

        var added = await Store.AddCorrectionAsync(
            cluster, await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 100)), Database.Redact("r"), proposalThreshold: 2, Token);

        Assert.Equal(ClusterJoin.Joined, added.Value);
        Assert.Equal(ClusterStatus.Open, (await Store.GetAsync(cluster, Token)).Value!.Status);
    }

    // DECISIONS P2-20: a correction that joins a proposed cluster raises its size but does not start a second proposal.
    [Fact]
    public async Task FR06_AddCorrection_ToAProposedClusterAtTheThreshold_DoesNotProposeAgain()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        await Store.AddCorrectionAsync(
            cluster, await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 0)), Database.Redact("r"), proposalThreshold: 2, Token);

        var added = await Store.AddCorrectionAsync(
            cluster, await fixture.StoreAsync(fixture.Chat(TestKeys.Session2, 100)), Database.Redact("r"), proposalThreshold: 2, Token);

        Assert.Equal(ClusterJoin.Joined, added.Value);
        Assert.Equal(ClusterStatus.Proposed, (await Store.GetAsync(cluster, Token)).Value!.Status);
    }

    [Fact]
    public async Task Get_AnUnknownCluster_ReturnsNull()
    {
        Assert.Null((await Store.GetAsync(7, Token)).Value);
    }

    // SPEC.md §7.4 and DECISIONS P2-20: C2 sees the open and proposed clusters of the same language, newest first by
    // created_at, at most 50.
    [Fact]
    public async Task FR06_ListForClustering_ReturnsOpenAndProposedClustersOfTheLanguageNewestFirst()
    {
        var older = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)), Created);
        var newer = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 1)), Created.AddMinutes(5));
        var proposed = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 2)), Created.AddMinutes(1));
        var closed = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 3)), Created.AddMinutes(9));
        await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 4, language: "python")), Created.AddMinutes(9));
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id = {proposed};");
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'closed' WHERE id = {closed};");

        var listed = (await Store.ListForClusteringAsync(Database.Redact("typescript"), Token)).Value;

        Assert.Equal([newer, proposed, older], listed.Select(cluster => cluster.Id));
    }

    [Fact]
    public async Task FR06_ListForClustering_ReturnsAtMostFifty()
    {
        for (var i = 0; i < IClusterStore.ClusteringLimit + 2; i++)
        {
            await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, i)), Created.AddSeconds(i));
        }

        var listed = (await Store.ListForClusteringAsync(Database.Redact("typescript"), Token)).Value;

        Assert.Equal(50, listed.Count);
        Assert.Equal(Created.AddSeconds(51), listed[0].CreatedAt);
    }

    // SPEC.md §7.5 step 4, DECISIONS P3-5 (b): a proposed cluster with no candidate closes as not_expressible.
    [Fact]
    public async Task FR07_CloseNotExpressible_ClosesAProposedClusterWithTheReason()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id = {cluster};");

        var closed = await Store.CloseNotExpressibleAsync(cluster, Token);

        Assert.True(closed.Value);
        var stored = (await Store.GetAsync(cluster, Token)).Value!;
        Assert.Equal((ClusterStatus.Closed, "not_expressible"), (stored.Status, stored.CloseReason));
    }

    // R-PAT-8: only a proposed cluster can close.
    [Theory]
    [InlineData("open", ClusterStatus.Open)]
    [InlineData("closed", ClusterStatus.Closed)]
    public async Task FR07_CloseNotExpressible_OfAClusterThatIsNotProposed_IsRefused(string status, ClusterStatus expected)
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        await Database.ExecuteAsync($"UPDATE clusters SET status = '{status}' WHERE id = {cluster};");

        var closed = await Store.CloseNotExpressibleAsync(cluster, Token);

        Assert.Equal(Tenet.Core.Results.ErrorCode.TransitionNotAllowed, closed.Error.Code);
        var stored = (await Store.GetAsync(cluster, Token)).Value!;
        Assert.Equal((expected, (string?)null), (stored.Status, stored.CloseReason));
    }

    // DECISIONS P3-4 note, P3-5 (b): a cluster with a candidate closes only through the candidate store.
    [Fact]
    public async Task FR07_CloseNotExpressible_OfAClusterWithACandidate_ChangesNothing()
    {
        var cluster = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)));
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id = {cluster};");
        var candidate = NewRuleCandidate.Learned(
            cluster,
            new NewCandidateRule(
                "a", Database.Redact("s"), Database.Redact("r"), "typescript", [Database.Redact("**/*.ts")],
                Database.Redact("{\"pattern\":\"x\"}"), null, null, Database.Redact("m")),
            Database.Redact("{}"));
        Assert.NotNull((await new SqliteRuleCandidateStore(Database.Connections).AddAsync(candidate, Token)).Value);

        var closed = await Store.CloseNotExpressibleAsync(cluster, Token);

        Assert.False(closed.Value);
        Assert.Equal(ClusterStatus.Proposed, (await Store.GetAsync(cluster, Token)).Value!.Status);
    }

    // SPEC.md §9 "Rule generation in learn", DECISIONS P3-7 (a): every proposed cluster without a candidate, oldest first
    // by id, whatever its language or creation time.
    [Fact]
    public async Task FR07_ListAwaitingGeneration_ReturnsProposedClustersWithoutACandidate_ById()
    {
        var first = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)), Created.AddMinutes(9));
        var open = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 1)));
        var withCandidate = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 2)));
        var closed = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 3)));
        var python = await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 4, language: "python")));
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'proposed' WHERE id IN ({first}, {withCandidate}, {python});");
        await Database.ExecuteAsync($"UPDATE clusters SET status = 'closed' WHERE id = {closed};");
        Assert.NotNull((await new SqliteRuleCandidateStore(Database.Connections).AddAsync(Candidate(withCandidate), Token)).Value);

        var listed = (await Store.ListAwaitingGenerationAsync(Token)).Value;

        Assert.Equal([first, python], listed.Select(cluster => cluster.Id));
        Assert.DoesNotContain(open, listed.Select(cluster => cluster.Id));
    }

    [Fact]
    public async Task CloseNotExpressible_OfAnUnknownCluster_ReturnsFalse()
    {
        Assert.False((await Store.CloseNotExpressibleAsync(7, Token)).Value);
    }

    [Fact]
    public async Task CreatedAt_IsStoredAsUtcIsoText()
    {
        await ClusterWith(await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0)), Created.ToOffset(TimeSpan.FromHours(-3)));

        Assert.Equal("2026-12-10T11:00:00.0000000+00:00", await Database.ScalarAsync("SELECT created_at FROM clusters;"));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewRuleCandidate Candidate(long cluster) => NewRuleCandidate.Learned(
        cluster,
        new NewCandidateRule(
            "a", Database.Redact("s"), Database.Redact("r"), "typescript", [Database.Redact("**/*.ts")],
            Database.Redact("{\"pattern\":\"x\"}"), null, null, Database.Redact("m")),
        Database.Redact("{}"));

    private NewCluster NewCluster(string ruleStatement) => new(Database.Redact(ruleStatement), Created);

    private async Task<long> ClusterWith(long correction, DateTimeOffset? createdAt = null)
    {
        var id = (await Store.AddAsync(new NewCluster(Database.Redact("r"), createdAt ?? Created), correction, Token)).Value;
        Assert.NotNull(id);
        return id.Value;
    }

    private async Task<int> SizeOf(long cluster) => (await Store.GetAsync(cluster, Token)).Value!.IndependentSize;

    private async Task<long?> ClusterOf(long correction) =>
        await Database.ScalarAsync($"SELECT cluster_id FROM corrections WHERE id = {correction};") is long id ? id : null;

    private async Task<string?> StatementOf(long correction) =>
        await Database.ScalarAsync($"SELECT rule_statement FROM corrections WHERE id = {correction};") as string;
}

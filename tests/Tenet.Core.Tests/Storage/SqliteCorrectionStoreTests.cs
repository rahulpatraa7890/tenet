using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// ICorrectionStore (SPEC.md §6, §7.2, §7.3; ARCHITECTURE.md §5 corrections) against a real temp-file database.
public sealed class SqliteCorrectionStoreTests : IAsyncLifetime
{
    private CorrectionStoreFixture fixture = null!;

    public async ValueTask InitializeAsync() => fixture = await CorrectionStoreFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    private SqliteCorrectionStore Store => fixture.Corrections;

    private StoreDatabase Database => fixture.Database;

    [Fact]
    public async Task FR05_AddAChatCorrection_ThenGet_ReturnsIt()
    {
        var added = await Store.AddAsync(fixture.Chat(TestKeys.Session1, 4096), Token);

        var correction = (await Store.GetAsync(EvidenceRef.ForChat(TestKeys.Session1, 4096, 0), Token)).Value;

        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
        Assert.NotNull(correction);
        Assert.Equal(
            (CorrectionSource.Chat, TestKeys.Session1, "claude-sonnet", (string?)null, "src/routes/orders.ts", "typescript", CorrectionStoreFixture.At),
            (correction.Source, correction.SessionId, correction.Model, correction.CommitSha, correction.File, correction.Language, correction.Timestamp));
        Assert.Equal(
            ("db.query(1);", "orderRepository.list();", "Use the repository layer.", (long?)null),
            (correction.Before, correction.After, correction.RuleStatement, correction.ClusterId));
        Assert.Equal($"{TestKeys.Session1}:4096:0", correction.EvidenceRef);
    }

    [Fact]
    public async Task FR04_AddASilentCorrection_ThenGet_ReturnsItWithItsCommit()
    {
        var evidence = EvidenceRef.ForSilentGit(TestKeys.Sha, TestKeys.Session1, 128, 2, 3);

        await Store.AddAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 3), Token);

        var correction = (await Store.GetAsync(evidence, Token)).Value;
        Assert.NotNull(correction);
        Assert.Equal(
            (CorrectionSource.SilentGit, TestKeys.Session1, TestKeys.Sha, (string?)null),
            (correction.Source, correction.SessionId, correction.CommitSha, correction.RuleStatement));
        Assert.Equal($"{TestKeys.Sha}:{TestKeys.Session1}:128:2:3", correction.EvidenceRef);
    }

    // ARCHITECTURE.md §5: the stored evidence_ref is built from keys only, in the documented form.
    [Fact]
    public async Task EvidenceRef_IsStoredInTheDocumentedForm()
    {
        await Store.AddAsync(fixture.Chat(TestKeys.Session1, 0), Token);
        await Store.AddAsync(fixture.Silent(TestKeys.Session2, TestKeys.OtherSha, 0), Token);

        Assert.Equal(
            $"chat {TestKeys.Session1}:0:0|silent_git {TestKeys.OtherSha}:{TestKeys.Session2}:128:2:0",
            await Database.ScalarAsync("SELECT group_concat(source || ' ' || evidence_ref, '|') FROM (SELECT * FROM corrections ORDER BY id);"));
    }

    // DECISIONS P2-15: a resumed learn finds the same correction again and must not store it twice.
    [Fact]
    public async Task Add_TheSameEvidenceTwice_KeepsTheFirstAndReturnsFalse()
    {
        await Store.AddAsync(fixture.Chat(TestKeys.Session1, 64), Token);

        var again = await Store.AddAsync(fixture.Chat(TestKeys.Session1, 64, ruleStatement: "Another statement."), Token);

        Assert.True(again.IsSuccess);
        Assert.False(again.Value);
        Assert.Equal(1L, await Database.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
        Assert.Equal(
            "Use the repository layer.",
            (await Store.GetAsync(EvidenceRef.ForChat(TestKeys.Session1, 64, 0), Token)).Value!.RuleStatement);
    }

    [Fact]
    public async Task Add_AnotherHunkOfTheSameRegion_IsStored()
    {
        await Store.AddAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 0), Token);

        var added = await Store.AddAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 1), Token);

        Assert.True(added.Value);
        Assert.Equal(2L, await Database.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
    }

    // SPEC.md §7.3: "after" is the AI's next edit to the same region if there is one.
    [Fact]
    public async Task Add_AChatCorrectionWithNoLaterEdit_ReadsBackNoAfter()
    {
        await Store.AddAsync(fixture.Chat(TestKeys.Session1, 8) with { After = null }, Token);

        Assert.Equal(DBNull.Value, await Database.ScalarAsync("SELECT \"after\" FROM corrections;"));
        Assert.Null((await Store.GetAsync(EvidenceRef.ForChat(TestKeys.Session1, 8, 0), Token)).Value!.After);
    }

    // SPEC.md §7.2 step 4: a silent correction's "after" is the committed text, so it always has one.
    [Fact]
    public async Task Add_ASilentCorrectionWithNoAfter_IsABug()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => Store.AddAsync(fixture.Silent(TestKeys.Session1, TestKeys.Sha, 0) with { After = null }, Token));

        Assert.Equal(0L, await Database.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
    }

    // SPEC.md §7.3: a chat correction is stored only when C1 gave a non-empty rule statement.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Add_AChatCorrectionWithNoRuleStatement_IsABug(string? ruleStatement)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => Store.AddAsync(fixture.Chat(TestKeys.Session1, 0, ruleStatement: ruleStatement), Token));

        Assert.Equal(0L, await Database.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
    }

    // SPEC.md §6: session id and commit sha are plain keys checked by format; a refused value is never echoed.
    [Theory]
    [InlineData("NOT-A-SESSION", TestKeys.Sha)]
    [InlineData("0b9d6c2e:1", TestKeys.Sha)]
    [InlineData(TestKeys.Session1 + "\n", TestKeys.Sha)]
    [InlineData(TestKeys.Session1, "a1b2c3d")]
    [InlineData(TestKeys.Session1, TestKeys.Sha + ":1")]
    public async Task Add_AKeyThatIsNotWellFormed_IsRefused(string sessionId, string commitSha)
    {
        var correction = fixture.Silent(TestKeys.Session1, TestKeys.Sha, 0) with
        {
            Evidence = EvidenceRef.ForSilentGit(commitSha, sessionId, 0, 0, 0),
        };

        var added = await Store.AddAsync(correction, Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.DoesNotContain(sessionId, added.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await Database.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
    }

    [Fact]
    public async Task Get_AnUnknownEvidence_ReturnsNull()
    {
        await Store.AddAsync(fixture.Chat(TestKeys.Session1, 0), Token);

        Assert.Null((await Store.GetAsync(EvidenceRef.ForChat(TestKeys.Session2, 0, 0), Token)).Value);
        Assert.Null((await Store.GetAsync(EvidenceRef.ForSilentGit(TestKeys.Sha, TestKeys.Session1, 0, 0, 0), Token)).Value);
    }

    // SPEC.md §7.4: every new correction is clustered; the ones not yet in a cluster are listed oldest first.
    [Fact]
    public async Task ListUnclustered_ReturnsTheCorrectionsInNoClusterOldestFirst()
    {
        var first = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0));
        var clustered = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 10));
        var third = await fixture.StoreAsync(fixture.Silent(TestKeys.Session2, TestKeys.Sha, 0));
        Assert.NotNull((await fixture.Clusters.AddAsync(new NewCluster(Database.Redact("r"), CorrectionStoreFixture.At), clustered, Token)).Value);

        var unclustered = (await Store.ListUnclusteredAsync(Token)).Value;

        Assert.Equal([first, third], unclustered.Select(correction => correction.Id));
    }

    // SPEC.md §7.5, DECISIONS P3-5 (b): rule generation reads its cluster's corrections, oldest first.
    [Fact]
    public async Task FR07_ListByCluster_ReturnsTheClustersCorrectionsOldestFirst()
    {
        var first = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 0));
        var other = await fixture.StoreAsync(fixture.Chat(TestKeys.Session1, 5));
        var second = await fixture.StoreAsync(fixture.Silent(TestKeys.Session2, TestKeys.Sha, 0));
        var cluster = (await fixture.Clusters.AddAsync(new NewCluster(Database.Redact("r"), CorrectionStoreFixture.At), first, Token)).Value!.Value;
        Assert.NotNull((await fixture.Clusters.AddAsync(new NewCluster(Database.Redact("r"), CorrectionStoreFixture.At), other, Token)).Value);
        Assert.Equal(ClusterJoin.Joined, (await fixture.Clusters.AddCorrectionAsync(cluster, second, Database.Redact("r"), 3, Token)).Value);

        var listed = (await Store.ListByClusterAsync(cluster, Token)).Value;

        Assert.Equal([first, second], listed.Select(correction => correction.Id));
        Assert.Empty((await Store.ListByClusterAsync(cluster + 100, Token)).Value);
    }

    [Fact]
    public async Task Timestamp_IsStoredAsUtcIsoText()
    {
        await Store.AddAsync(
            fixture.Chat(TestKeys.Session1, 0) with { Timestamp = CorrectionStoreFixture.At.ToOffset(TimeSpan.FromHours(5)) },
            Token);

        Assert.Equal("2026-12-10T09:15:00.0000000+00:00", await Database.ScalarAsync("SELECT ts FROM corrections;"));
    }

    private static CancellationToken Token => StoreDatabase.Token;
}

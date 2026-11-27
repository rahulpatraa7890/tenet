using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// ICommitStore (SPEC.md §6, §7.1 commits) against a real temp-file database.
public sealed class SqliteCommitStoreTests : IAsyncLifetime
{
    private const string Sha = TestKeys.Sha;
    private const string PatchId = TestKeys.PatchId;
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 30, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteCommitStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteCommitStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Add_ThenGet_ReturnsTheCommitWithItsFiles()
    {
        var added = await store.AddAsync(NewCommit(Sha, "src/a.ts", "src/routes/orders.ts"), Token);

        var commit = (await store.GetAsync(Sha, Token)).Value;

        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
        Assert.NotNull(commit);
        Assert.Equal((Sha, PatchId, At, "Dev <dev@example.com>", "Move query to repository"),
            (commit.Sha, commit.PatchId, commit.Timestamp, commit.Author, commit.Message));
        Assert.Equal(["src/a.ts", "src/routes/orders.ts"], commit.Files);
    }

    // SPEC.md §7.1 (owner decision 2026-11-26): plain sync records HEAD only when no commit is stored yet.
    [Fact]
    public async Task GetCount_IsTheNumberOfStoredCommits()
    {
        Assert.Equal(0L, (await store.GetCountAsync(Token)).Value);

        await store.AddAsync(NewCommit(Sha), Token);
        await store.AddAsync(NewCommit(TestKeys.OtherSha) with { PatchId = null }, Token);

        Assert.Equal(2L, (await store.GetCountAsync(Token)).Value);
    }

    // ARCHITECTURE.md §5: merge and empty commits have no patch id.
    [Fact]
    public async Task Add_ACommitWithoutAPatchId_ReadsBackNull()
    {
        await store.AddAsync(NewCommit(Sha) with { PatchId = null }, Token);

        Assert.Equal(DBNull.Value, await database.ScalarAsync("SELECT patch_id FROM commits;"));
        Assert.Null(((await store.GetAsync(Sha, Token)).Value)!.PatchId);
    }

    // ARCHITECTURE.md §5: files_json is a JSON array of file names.
    [Fact]
    public async Task Files_AreStoredAsAJsonArray()
    {
        await store.AddAsync(NewCommit(Sha, "src/a.ts", "docs/\"quoted\" é.md"), Token);

        Assert.Equal(
            "[\"src/a.ts\",\"docs/\\u0022quoted\\u0022 \\u00E9.md\"]",
            await database.ScalarAsync("SELECT files_json FROM commits;"));
        Assert.Equal(["src/a.ts", "docs/\"quoted\" é.md"], ((await store.GetAsync(Sha, Token)).Value)!.Files);
    }

    [Fact]
    public async Task Add_ACommitWithNoFiles_ReadsBackAnEmptyList()
    {
        await store.AddAsync(NewCommit(Sha), Token);

        Assert.Equal("[]", await database.ScalarAsync("SELECT files_json FROM commits;"));
        Assert.Empty(((await store.GetAsync(Sha, Token)).Value)!.Files);
    }

    [Fact]
    public async Task Add_AShaAlreadyStored_KeepsTheFirstAndReturnsFalse()
    {
        await store.AddAsync(NewCommit(Sha, "src/a.ts"), Token);

        var added = await store.AddAsync(NewCommit(Sha, "src/b.ts"), Token);

        Assert.True(added.IsSuccess);
        Assert.False(added.Value);
        Assert.Equal(["src/a.ts"], ((await store.GetAsync(Sha, Token)).Value)!.Files);
    }

    // SPEC.md §7.1: a patch_id already present is not recorded again (an amended or rebased commit counts once).
    [Fact]
    public async Task Add_APatchIdAlreadyStoredUnderAnotherSha_KeepsTheFirstAndReturnsFalse()
    {
        await store.AddAsync(NewCommit(Sha, "src/a.ts"), Token);

        var added = await store.AddAsync(NewCommit(TestKeys.OtherSha, "src/a.ts"), Token);

        Assert.True(added.IsSuccess);
        Assert.False(added.Value);
        Assert.Null((await store.GetAsync(TestKeys.OtherSha, Token)).Value);
        Assert.Equal(1L, await database.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    // SPEC.md §6: merge and empty commits have no patch id; they are told apart by sha only.
    [Fact]
    public async Task Add_TwoCommitsWithoutAPatchId_AreBothStored()
    {
        await store.AddAsync(NewCommit(Sha) with { PatchId = null }, Token);

        var added = await store.AddAsync(NewCommit(TestKeys.OtherSha) with { PatchId = null }, Token);

        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
        Assert.Equal(2L, await database.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    [Fact]
    public async Task Add_ADifferentPatchIdUnderAnotherSha_IsStored()
    {
        await store.AddAsync(NewCommit(Sha), Token);

        var added = await store.AddAsync(NewCommit(TestKeys.OtherSha) with { PatchId = TestKeys.ContentHash }, Token);

        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
    }

    // SPEC.md §6: sha and patch id are plain keys checked by format (lowercase hex, SHA-1 or SHA-256 length).
    [Theory]
    [InlineData("a1b2c3d", PatchId)]
    [InlineData("A1B2C3D4E5F60718293A4B5C6D7E8F9012345678", PatchId)]
    [InlineData("g1b2c3d4e5f60718293a4b5c6d7e8f9012345678", PatchId)]
    [InlineData(Sha + "\n", PatchId)]
    [InlineData(Sha, "not-a-patch-id")]
    [InlineData(Sha, "")]
    public async Task Add_AShaOrPatchIdThatIsNotWellFormed_IsRefused(string sha, string patchId)
    {
        var added = await store.AddAsync(NewCommit(sha) with { PatchId = patchId }, Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM commits;"));
    }

    [Fact]
    public async Task Add_ASha256Repository_IsAccepted()
    {
        var added = await store.AddAsync(NewCommit(TestKeys.ContentHash) with { PatchId = TestKeys.ContentHash }, Token);

        Assert.True(added.IsSuccess);
        Assert.NotNull((await store.GetAsync(TestKeys.ContentHash, Token)).Value);
    }

    [Fact]
    public async Task Get_AnUnknownSha_ReturnsNull()
    {
        await store.AddAsync(NewCommit(Sha), Token);

        Assert.Null((await store.GetAsync(TestKeys.OtherSha, Token)).Value);
    }

    [Fact]
    public async Task Timestamp_IsStoredAsUtcIsoText()
    {
        await store.AddAsync(NewCommit(Sha) with { Timestamp = At.ToOffset(TimeSpan.FromHours(-5)) }, Token);

        Assert.Equal("2026-11-25T10:30:00.0000000+00:00", await database.ScalarAsync("SELECT ts FROM commits;"));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewCommit NewCommit(string sha, params string[] files) => new(
        sha,
        PatchId,
        At,
        database.Redact("Dev <dev@example.com>"),
        database.Redact("Move query to repository"),
        [.. files.Select(database.Redact)]);
}

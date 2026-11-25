using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// ICommitStore (SPEC.md §6, §7.1 commits) against a real temp-file database.
public sealed class SqliteCommitStoreTests : IAsyncLifetime
{
    private const string Sha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string PatchId = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567";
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

        var commit = await store.GetAsync(Sha, Token);

        Assert.True(added);
        Assert.NotNull(commit);
        Assert.Equal((Sha, PatchId, At, "Dev <dev@example.com>", "Move query to repository"),
            (commit.Sha, commit.PatchId, commit.Timestamp, commit.Author, commit.Message));
        Assert.Equal(["src/a.ts", "src/routes/orders.ts"], commit.Files);
    }

    // ARCHITECTURE.md §5: files_json is a JSON array of file names.
    [Fact]
    public async Task Files_AreStoredAsAJsonArray()
    {
        await store.AddAsync(NewCommit(Sha, "src/a.ts", "docs/\"quoted\" é.md"), Token);

        Assert.Equal(
            "[\"src/a.ts\",\"docs/\\u0022quoted\\u0022 \\u00E9.md\"]",
            await database.ScalarAsync("SELECT files_json FROM commits;"));
        Assert.Equal(["src/a.ts", "docs/\"quoted\" é.md"], (await store.GetAsync(Sha, Token))!.Files);
    }

    [Fact]
    public async Task Add_ACommitWithNoFiles_ReadsBackAnEmptyList()
    {
        await store.AddAsync(NewCommit(Sha), Token);

        Assert.Equal("[]", await database.ScalarAsync("SELECT files_json FROM commits;"));
        Assert.Empty((await store.GetAsync(Sha, Token))!.Files);
    }

    [Fact]
    public async Task Add_AShaAlreadyStored_KeepsTheFirstAndReturnsFalse()
    {
        await store.AddAsync(NewCommit(Sha, "src/a.ts"), Token);

        var added = await store.AddAsync(NewCommit(Sha, "src/b.ts"), Token);

        Assert.False(added);
        Assert.Equal(["src/a.ts"], (await store.GetAsync(Sha, Token))!.Files);
    }

    [Fact]
    public async Task Get_AnUnknownSha_ReturnsNull()
    {
        await store.AddAsync(NewCommit(Sha), Token);

        Assert.Null(await store.GetAsync("ffffffffffffffffffffffffffffffffffffffff", Token));
    }

    [Fact]
    public async Task Timestamp_IsStoredAsUtcIsoText()
    {
        await store.AddAsync(NewCommit(Sha) with { Timestamp = At.ToOffset(TimeSpan.FromHours(-5)) }, Token);

        Assert.Equal("2026-11-25T10:30:00.0000000+00:00", await database.ScalarAsync("SELECT ts FROM commits;"));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewCommit NewCommit(string sha, params string[] files) => new(
        database.Redact(sha),
        database.Redact(PatchId),
        At,
        database.Redact("Dev <dev@example.com>"),
        database.Redact("Move query to repository"),
        [.. files.Select(database.Redact)]);
}

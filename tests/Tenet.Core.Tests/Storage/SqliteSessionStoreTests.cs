using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// ISessionStore (SPEC.md §6, R-PAT-4) against a real temp-file database migrated with Tenet's own migrations.
public sealed class SqliteSessionStoreTests : IAsyncLifetime
{
    private static readonly DateTimeOffset StartedAt = new(2026, 11, 25, 10, 12, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteSessionStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteSessionStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Add_ThenGet_ReturnsTheSessionActiveAndUnread()
    {
        var added = await store.AddAsync(NewSession("s1"), Token);

        var session = await store.GetAsync("s1", Token);

        Assert.True(added);
        Assert.Equal(
            new Session("s1", AiTool.ClaudeCode, "claude-opus-4", "/home/dev/.claude/projects/p/s1.jsonl", 0, StartedAt, null, SessionStatus.Active),
            session);
    }

    [Fact]
    public async Task Add_WithoutATranscriptPath_StoresNull()
    {
        await store.AddAsync(NewSession("s1") with { TranscriptPath = null }, Token);

        Assert.Null((await store.GetAsync("s1", Token))!.TranscriptPath);
    }

    // ARCHITECTURE.md §5: sessions.tool is claude-code or cursor.
    [Theory]
    [InlineData(AiTool.ClaudeCode, "claude-code")]
    [InlineData(AiTool.Cursor, "cursor")]
    public async Task Add_StoresTheToolWithItsDataModelName(AiTool tool, string stored)
    {
        await store.AddAsync(NewSession("s1") with { Tool = tool }, Token);

        Assert.Equal(stored, await database.ScalarAsync("SELECT tool FROM sessions;"));
        Assert.Equal(tool, (await store.GetAsync("s1", Token))!.Tool);
    }

    // A SessionStart hook fires again on resume; the first registration and its read offset are kept.
    [Fact]
    public async Task Add_AnIdAlreadyStored_KeepsTheFirstAndReturnsFalse()
    {
        await store.AddAsync(NewSession("s1"), Token);
        await database.ExecuteAsync("UPDATE sessions SET read_offset = 42;");

        var added = await store.AddAsync(NewSession("s1") with { Model = database.Redact("other-model") }, Token);

        var session = await store.GetAsync("s1", Token);
        Assert.False(added);
        Assert.Equal("claude-opus-4", session!.Model);
        Assert.Equal(42, session.ReadOffset);
    }

    [Fact]
    public async Task Get_AnUnknownId_ReturnsNull()
    {
        await store.AddAsync(NewSession("s1"), Token);

        Assert.Null(await store.GetAsync("s2", Token));
    }

    // SPEC.md §5.7: every timestamp is ISO 8601 text in UTC, "O" format.
    [Fact]
    public async Task StartedAt_IsStoredAsUtcIsoText()
    {
        var local = new DateTimeOffset(2026, 11, 25, 12, 12, 0, TimeSpan.FromHours(2));

        await store.AddAsync(NewSession("s1") with { StartedAt = local }, Token);

        Assert.Equal("2026-11-25T10:12:00.0000000+00:00", await database.ScalarAsync("SELECT started_at FROM sessions;"));
        var read = (await store.GetAsync("s1", Token))!.StartedAt;
        Assert.Equal(local, read);
        Assert.Equal(TimeSpan.Zero, read.Offset);
    }

    [Fact]
    public async Task Get_ReadsAnEndedSession()
    {
        await store.AddAsync(NewSession("s1"), Token);
        await database.ExecuteAsync(
            "UPDATE sessions SET status = 'ended', ended_at = '2026-11-25T11:00:00.0000000+00:00';");

        var session = await store.GetAsync("s1", Token);

        Assert.Equal(SessionStatus.Ended, session!.Status);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 11, 0, 0, TimeSpan.Zero), session.EndedAt);
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewSession NewSession(string id) => new(
        database.Redact(id),
        AiTool.ClaudeCode,
        database.Redact("claude-opus-4"),
        database.Redact("/home/dev/.claude/projects/p/s1.jsonl"),
        StartedAt);
}

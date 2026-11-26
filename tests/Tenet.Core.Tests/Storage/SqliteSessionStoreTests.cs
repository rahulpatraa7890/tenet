using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Tests.Redaction;

namespace Tenet.Core.Tests.Storage;

// ISessionStore (SPEC.md §6, R-PAT-4) against a real temp-file database migrated with Tenet's own migrations.
public sealed class SqliteSessionStoreTests : IAsyncLifetime
{
    private const string Id = TestKeys.Session1;

    // A fully qualified path on every OS, under the temp folder (R-TEST-4: never the real home folder).
    private static readonly string TranscriptPath = Path.Combine(Path.GetTempPath(), "claude", "projects", "p", TestKeys.Session1 + ".jsonl");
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
        var added = await store.AddAsync(NewSession(Id), Token);

        var session = (await store.GetAsync(Id, Token)).Value;

        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
        Assert.Equal(
            new Session(Id, AiTool.ClaudeCode, "claude-opus-4", TranscriptPath, 0, StartedAt, null, SessionStatus.Active),
            session);
    }

    [Fact]
    public async Task Add_WithoutATranscriptPath_StoresNull()
    {
        await store.AddAsync(NewSession(Id) with { TranscriptPath = null }, Token);

        Assert.Null(((await store.GetAsync(Id, Token)).Value)!.TranscriptPath);
    }

    // ARCHITECTURE.md §5: sessions.tool is claude-code or cursor.
    [Theory]
    [InlineData(AiTool.ClaudeCode, "claude-code")]
    [InlineData(AiTool.Cursor, "cursor")]
    public async Task Add_StoresTheToolWithItsDataModelName(AiTool tool, string stored)
    {
        await store.AddAsync(NewSession(Id) with { Tool = tool }, Token);

        Assert.Equal(stored, await database.ScalarAsync("SELECT tool FROM sessions;"));
        Assert.Equal(tool, ((await store.GetAsync(Id, Token)).Value)!.Tool);
    }

    // A SessionStart hook fires again on resume; the first registration and its read offset are kept.
    [Fact]
    public async Task Add_AnIdAlreadyStored_KeepsTheFirstAndReturnsFalse()
    {
        await store.AddAsync(NewSession(Id), Token);
        await database.ExecuteAsync("UPDATE sessions SET read_offset = 42;");

        var added = await store.AddAsync(NewSession(Id) with { Model = database.Redact("other-model") }, Token);

        var session = (await store.GetAsync(Id, Token)).Value;
        Assert.True(added.IsSuccess);
        Assert.False(added.Value);
        Assert.Equal("claude-opus-4", session!.Model);
        Assert.Equal(42, session.ReadOffset);
    }

    // SPEC.md §6: a session id is a plain key checked by format; anything else is refused, and the refused value is
    // never repeated in the message, since it may be a secret (R-ERR-5).
    [Theory]
    [InlineData("s1")]
    [InlineData("0B9D6C2E-6F1A-4C3E-9A51-2F7D8E4B1A01")]
    [InlineData("0b9d6c2e 6f1a")]
    [InlineData(TestKeys.Session1 + "\n")]
    [InlineData("")]
    [InlineData("secret")]
    public async Task Add_AnIdThatIsNotAKey_IsRefusedAndNothingIsStored(string id)
    {
        var value = id == "secret" ? "sk-" + FakeSecret.Filler(40) : id;

        var added = await store.AddAsync(NewSession(value), Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.Contains("session id", added.Error.Message, StringComparison.Ordinal);
        if (value.Length > 0)
        {
            Assert.DoesNotContain(value, added.Error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    // SPEC.md §6 (owner decision): transcript_path is a plain path, because tenet sync reopens the transcript from
    // it, so it must be fully qualified; anything else is refused and never echoed.
    [Theory]
    [InlineData("projects/p/s1.jsonl")]
    [InlineData("s1.jsonl")]
    [InlineData("")]
    [InlineData("secret")]
    public async Task Add_ATranscriptPathThatIsNotFullyQualified_IsRefusedAndNothingIsStored(string path)
    {
        var value = path == "secret" ? "token=" + FakeSecret.Filler(40) : path;

        var added = await store.AddAsync(NewSession(Id) with { TranscriptPath = value }, Token);

        Assert.False(added.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.Contains("transcript path", added.Error.Message, StringComparison.Ordinal);
        if (value.Length > 0)
        {
            Assert.DoesNotContain(value, added.Error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    [Fact]
    public async Task Add_AFullyQualifiedTranscriptPath_IsStoredAsGiven()
    {
        await store.AddAsync(NewSession(Id), Token);

        Assert.Equal(TranscriptPath, await database.ScalarAsync("SELECT transcript_path FROM sessions;"));
    }

    [Fact]
    public async Task Get_AnUnknownId_ReturnsNull()
    {
        await store.AddAsync(NewSession(Id), Token);

        Assert.Null((await store.GetAsync(TestKeys.Session2, Token)).Value);
    }

    // SPEC.md §5.7: every timestamp is ISO 8601 text in UTC, "O" format.
    [Fact]
    public async Task StartedAt_IsStoredAsUtcIsoText()
    {
        var local = new DateTimeOffset(2026, 11, 25, 12, 12, 0, TimeSpan.FromHours(2));

        await store.AddAsync(NewSession(Id) with { StartedAt = local }, Token);

        Assert.Equal("2026-11-25T10:12:00.0000000+00:00", await database.ScalarAsync("SELECT started_at FROM sessions;"));
        var read = ((await store.GetAsync(Id, Token)).Value)!.StartedAt;
        Assert.Equal(local, read);
        Assert.Equal(TimeSpan.Zero, read.Offset);
    }

    [Fact]
    public async Task Get_ReadsAnEndedSession()
    {
        await store.AddAsync(NewSession(Id), Token);
        await database.ExecuteAsync(
            "UPDATE sessions SET status = 'ended', ended_at = '2026-11-25T11:00:00.0000000+00:00';");

        var session = (await store.GetAsync(Id, Token)).Value;

        Assert.Equal(SessionStatus.Ended, session!.Status);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 11, 0, 0, TimeSpan.Zero), session.EndedAt);
    }

    // SPEC.md §7.1 step 3 (owner decision 2026-11-26): a missing transcript is logged once per session. Only the first
    // call finds it not yet noted, so only that caller logs, even when hooks run in parallel.
    [Fact]
    public async Task FR01_NoteTranscriptMissing_IsTrueOnlyTheFirstTime()
    {
        await store.AddAsync(NewSession(Id), Token);
        await store.AddAsync(NewSession(TestKeys.Session2), Token);

        var first = await store.NoteTranscriptMissingAsync(Id, Token);
        var second = await store.NoteTranscriptMissingAsync(Id, Token);
        var other = await store.NoteTranscriptMissingAsync(TestKeys.Session2, Token);

        Assert.True(first.Value);
        Assert.False(second.Value);
        Assert.True(other.Value);
    }

    [Fact]
    public async Task NoteTranscriptMissing_ForASessionThatIsNotStored_IsFalse()
    {
        Assert.False((await store.NoteTranscriptMissingAsync(Id, Token)).Value);
    }

    [Fact]
    public async Task NoteTranscriptMissing_WithAnIdThatIsNotAKey_IsRefusedWithoutEchoingIt()
    {
        var noted = await store.NoteTranscriptMissingAsync("NOT A KEY", Token);

        Assert.False(noted.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, noted.Error.Code);
        Assert.DoesNotContain("NOT A KEY", noted.Error.Message, StringComparison.Ordinal);
    }

    // SPEC.md §7.9 (T1.13): each hook call stores the session's current model. The Stop hook closes the session (§3.1);
    // Claude Code fires Stop at the end of every turn, so a later call of the same session marks it active again.
    [Fact]
    public async Task UpdateState_SetsTheModel_AndEndsTheSession()
    {
        await store.AddAsync(NewSession(Id), Token);
        var endedAt = new DateTimeOffset(2026, 11, 25, 13, 0, 0, TimeSpan.FromHours(2));

        var updated = await store.UpdateStateAsync(Id, database.Redact("claude-haiku-5-5"), SessionStatus.Ended, endedAt, Token);

        var session = (await store.GetAsync(Id, Token)).Value!;
        Assert.True(updated.Value);
        Assert.Equal(("claude-haiku-5-5", SessionStatus.Ended, (DateTimeOffset?)endedAt), (session.Model, session.Status, session.EndedAt));
        Assert.Equal("2026-11-25T11:00:00.0000000+00:00", await database.ScalarAsync("SELECT ended_at FROM sessions;"));
    }

    [Fact]
    public async Task UpdateState_Active_ReopensAnEndedSession_AndKeepsItsReadOffset()
    {
        await store.AddAsync(NewSession(Id), Token);
        await database.ExecuteAsync(
            "UPDATE sessions SET status = 'ended', ended_at = '2026-11-25T11:00:00.0000000+00:00', read_offset = 42;");

        var updated = await store.UpdateStateAsync(Id, database.Redact("claude-opus-4"), SessionStatus.Active, StartedAt, Token);

        var session = (await store.GetAsync(Id, Token)).Value!;
        Assert.True(updated.Value);
        Assert.Equal((SessionStatus.Active, (DateTimeOffset?)null, 42L), (session.Status, session.EndedAt, session.ReadOffset));
    }

    // T1.13 review N2: a hook whose lines another hook stored first changes the status only; the model that hook stored stays.
    [Fact]
    public async Task UpdateState_WithoutAModel_KeepsTheStoredModel()
    {
        await store.AddAsync(NewSession(Id), Token);
        await store.UpdateStateAsync(Id, database.Redact("claude-haiku-5-5"), SessionStatus.Active, StartedAt, Token);

        var updated = await store.UpdateStateAsync(Id, null, SessionStatus.Ended, StartedAt, Token);

        var session = (await store.GetAsync(Id, Token)).Value!;
        Assert.True(updated.Value);
        Assert.Equal(("claude-haiku-5-5", SessionStatus.Ended), (session.Model, session.Status));
    }

    [Fact]
    public async Task UpdateState_ForASessionThatIsNotStored_IsFalse_AndStoresNothing()
    {
        var updated = await store.UpdateStateAsync(Id, database.Redact("m"), SessionStatus.Active, StartedAt, Token);

        Assert.True(updated.IsSuccess);
        Assert.False(updated.Value);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM sessions;"));
    }

    [Fact]
    public async Task UpdateState_WithAnIdThatIsNotAKey_IsRefusedWithoutEchoingIt()
    {
        var updated = await store.UpdateStateAsync("NOT A KEY", database.Redact("m"), SessionStatus.Active, StartedAt, Token);

        Assert.False(updated.IsSuccess);
        Assert.Equal(ErrorCode.KeyFormatInvalid, updated.Error.Code);
        Assert.DoesNotContain("NOT A KEY", updated.Error.Message, StringComparison.Ordinal);
    }

    // SPEC.md §2 (`tenet sync`): every session whose transcript can be reopened, oldest first.
    [Fact]
    public async Task ListWithTranscript_ReturnsTheSessionsThatHaveATranscriptPath_OldestFirst()
    {
        await store.AddAsync(NewSession(TestKeys.Session2) with { StartedAt = StartedAt.AddHours(1) }, Token);
        await store.AddAsync(NewSession(Id), Token);
        await store.AddAsync(NewSession("0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a03") with { TranscriptPath = null }, Token);

        var sessions = (await store.ListWithTranscriptAsync(Token)).Value;

        Assert.Equal([Id, TestKeys.Session2], sessions.Select(session => session.Id));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private NewSession NewSession(string id) => new(
        id,
        AiTool.ClaudeCode,
        database.Redact("claude-opus-4"),
        TranscriptPath,
        StartedAt);
}

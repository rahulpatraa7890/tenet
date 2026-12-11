using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// The queries silent corrections need (SPEC.md §7.2 "AI edits", "Bookkeeping", "Matching"; DECISIONS P2-2a, P2-3,
// P2-29) against a real temp-file database.
public sealed class SilentCorrectionQueryTests : IAsyncLifetime
{
    private const string S1 = TestKeys.Session1;
    private const string S2 = TestKeys.Session2;
    private const string File = "src/a.ts";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteAiEditStore aiEdits = null!;
    private SqliteCommitStore commits = null!;
    private SqliteEventStore events = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        aiEdits = new SqliteAiEditStore(database.Connections);
        commits = new SqliteCommitStore(database.Connections);
        events = new SqliteEventStore(database.Connections);
        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { S1, S2 })
        {
            Assert.True((await sessions.AddAsync(new NewSession(id, AiTool.ClaudeCode, database.Redact("m"), null, T0), Token)).IsSuccess);
        }
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ListUnmatched_ReturnsEditsOfTheFileBeforeTheTime_WithTheirReplacedText()
    {
        await AddEditAsync(S1, 10, File, "\"old\"", "new();", replaceAll: true, T0.AddMinutes(1));
        await AddEditAsync(S1, 20, File, "null", "whole file", replaceAll: false, T0.AddMinutes(2));
        await AddEditAsync(S1, 30, "src/other.ts", "\"x\"", "y", replaceAll: false, T0.AddMinutes(3));
        await AddEditAsync(S1, 40, File, "\"late\"", "z", replaceAll: false, T0.AddMinutes(10));

        var listed = (await aiEdits.ListUnmatchedAsync(File, T0.AddMinutes(5), Token)).Value;

        Assert.Equal([10L, 20L], listed.Select(e => e.AiEdit.LineOffset));
        Assert.Equal("old", listed[0].ReplacedText);
        Assert.True(listed[0].ReplaceAll);
        Assert.Equal("new();", listed[0].AiEdit.AfterText);
        Assert.Null(listed[1].ReplacedText);
        Assert.False(listed[1].ReplaceAll);
    }

    // SPEC.md §7.1 step 6: an edit event stored before replace_all was captured has no such field; it reads as false.
    [Fact]
    public async Task ListUnmatched_ReadsAMissingReplaceAllAsFalse()
    {
        await AddEditAsync(S1, 10, File, "\"old\"", "new", replaceAll: null, T0);

        Assert.False(Assert.Single((await aiEdits.ListUnmatchedAsync(File, T0.AddMinutes(1), Token)).Value).ReplaceAll);
    }

    [Fact]
    public async Task ListUnmatched_ComparesTheFileExactly()
    {
        await AddEditAsync(S1, 10, "src/A.ts", "\"a\"", "b", replaceAll: false, T0);

        Assert.Empty((await aiEdits.ListUnmatchedAsync(File, T0.AddMinutes(1), Token)).Value);
    }

    [Fact]
    public async Task ListUnmatched_IsInTranscriptOrderPerSession()
    {
        await AddEditAsync(S2, 5, File, "\"a\"", "b", replaceAll: false, T0);
        await AddEditAsync(S1, 30, File, "\"a\"", "b", replaceAll: false, T0);
        await AddEditAsync(S1, 10, File, "\"a\"", "b", replaceAll: false, T0);

        var listed = (await aiEdits.ListUnmatchedAsync(File, T0.AddMinutes(1), Token)).Value;

        Assert.Equal([(S1, 10L), (S1, 30L), (S2, 5L)], listed.Select(e => (e.AiEdit.SessionId, e.AiEdit.LineOffset)));
    }

    [Fact]
    public async Task FR04_MarkScanned_MatchesTheEdits_SoTheyAreNotListedAgain_AndMarksTheCommit()
    {
        await AddCommitAsync(TestKeys.Sha, TestKeys.PatchId, T0.AddMinutes(5));
        var id = await AddEditAsync(S1, 10, File, "\"a\"", "b", replaceAll: false, T0);

        Assert.Equal([TestKeys.Sha], (await commits.ListUnscannedAsync(Token)).Value.Select(c => c.Sha));
        Assert.True((await commits.MarkScannedAsync(TestKeys.Sha, T0.AddHours(1), [id], Token)).IsSuccess);

        Assert.Empty((await aiEdits.ListUnmatchedAsync(File, T0.AddHours(2), Token)).Value);
        Assert.Empty((await commits.ListUnscannedAsync(Token)).Value);
        Assert.Equal(TestKeys.Sha, await database.ScalarAsync($"SELECT matched_commit_sha FROM ai_edits WHERE id = {id};"));
    }

    [Fact]
    public async Task MarkScanned_NeverMovesAnEditMatchedToAnEarlierCommit()
    {
        await AddCommitAsync(TestKeys.Sha, TestKeys.PatchId, T0.AddMinutes(5));
        await AddCommitAsync(TestKeys.OtherSha, null, T0.AddMinutes(6));
        var id = await AddEditAsync(S1, 10, File, "\"a\"", "b", replaceAll: false, T0);
        await commits.MarkScannedAsync(TestKeys.Sha, T0.AddHours(1), [id], Token);

        await commits.MarkScannedAsync(TestKeys.OtherSha, T0.AddHours(1), [id], Token);

        Assert.Equal(TestKeys.Sha, await database.ScalarAsync($"SELECT matched_commit_sha FROM ai_edits WHERE id = {id};"));
    }

    [Fact]
    public async Task ListUnscanned_IsOldestFirst()
    {
        await AddCommitAsync(TestKeys.OtherSha, null, T0.AddMinutes(9));
        await AddCommitAsync(TestKeys.Sha, null, T0.AddMinutes(1));

        Assert.Equal([TestKeys.Sha, TestKeys.OtherSha], (await commits.ListUnscannedAsync(Token)).Value.Select(c => c.Sha));
    }

    // DECISIONS P2-3: another commit with the same patch id already scanned.
    [Fact]
    public async Task FR04_IsPatchScanned_IsTrueOnlyForAnotherScannedCommitWithThatPatch()
    {
        await AddCommitAsync(TestKeys.Sha, TestKeys.PatchId, T0);
        Assert.False((await commits.IsPatchScannedAsync(TestKeys.PatchId, TestKeys.Sha, Token)).Value);

        await database.ExecuteAsync(
            $"INSERT INTO commits (sha, patch_id, ts, author, message, files_json, corrections_scanned_at) " +
            $"VALUES ('{TestKeys.OtherSha}', '{TestKeys.PatchId}', '{T0:O}', 'a', 'm', '[]', '{T0:O}');");

        Assert.True((await commits.IsPatchScannedAsync(TestKeys.PatchId, TestKeys.Sha, Token)).Value);
        Assert.False((await commits.IsPatchScannedAsync(TestKeys.PatchId, TestKeys.OtherSha, Token)).Value);
    }

    // SPEC.md §7.2 AiAuthoredFilter: any AI edit (any session) made before the commit.
    [Fact]
    public async Task ListWrittenBefore_ReturnsEveryAiEditBeforeTheTime_AnyFileAnySession()
    {
        var first = await AddEditAsync(S1, 10, File, "\"a\"", "one", replaceAll: false, T0);
        var second = await AddEditAsync(S2, 10, "src/b.ts", "null", "two", replaceAll: false, T0.AddMinutes(1));
        await AddEditAsync(S2, 20, File, "\"a\"", "late", replaceAll: false, T0.AddMinutes(9));

        var written = (await aiEdits.ListWrittenBeforeAsync(T0.AddMinutes(5), Token)).Value;

        Assert.Equal([(first, T0, "one"), (second, T0.AddMinutes(1), "two")], written.Select(w => (w.AiEditId, w.Timestamp, w.Text)));
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private async Task AddCommitAsync(string sha, string? patchId, DateTimeOffset at) =>
        Assert.True((await commits.AddAsync(
            new NewCommit(sha, patchId, at, database.Redact("dev"), database.Redact("msg"), [database.Redact(File)]), Token)).Value);

    // Stores the edit event (its payload as capture writes it) and the AI edit; replaced is a JSON value ("null" for a
    // Write); a null replaceAll leaves the field out, as edit events stored before it was captured do.
    private async Task<long> AddEditAsync(
        string session, long lineOffset, string file, string replaced, string written, bool? replaceAll, DateTimeOffset at)
    {
        var replaceAllField = replaceAll is null ? string.Empty : $",\"replace_all\":{(replaceAll.Value ? "true" : "false")}";
        var payload = $"{{\"model\":\"m\",\"tool\":\"Edit\",\"file\":\"{file}\",\"replaced\":{replaced},\"written\":\"{written}\"{replaceAllField}}}";
        Assert.True((await events.AddAsync(
            new NewEvent(session, lineOffset, 0, at, EventKind.Edit, database.Redact(file), database.Redact(payload)), Token)).Value);
        Assert.True((await aiEdits.AddAsync(
            new NewAiEdit(session, lineOffset, 0, database.Redact("m"), database.Redact(file), null, database.Redact(written), at, AiEditSource.Live),
            Token)).Value);
        return (long)(await database.ScalarAsync(
            $"SELECT id FROM ai_edits WHERE session_id = '{session}' AND line_offset = {lineOffset};"))!;
    }
}

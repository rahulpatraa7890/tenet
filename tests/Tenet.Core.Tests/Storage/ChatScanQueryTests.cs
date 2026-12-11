using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// The queries chat corrections need (SPEC.md §7.3 "Which messages", "Bookkeeping"; DECISIONS P2-30) against a real
// temp-file database.
public sealed class ChatScanQueryTests : IAsyncLifetime
{
    private const string S1 = TestKeys.Session1;
    private const string S2 = TestKeys.Session2;
    private const string File = "src/a.ts";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteEventStore events = null!;
    private SqliteAiEditStore aiEdits = null!;

    private IChatScanStore Store => events;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        events = new SqliteEventStore(database.Connections);
        aiEdits = new SqliteAiEditStore(database.Connections);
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
    public async Task FR05_ListSessions_GivesEachSessionWithAnUnjudgedUserMessage_Once()
    {
        await AddMessageAsync(S2, 10, "a", T0);
        await AddMessageAsync(S1, 10, "b", T0.AddMinutes(1));
        await AddMessageAsync(S1, 20, "c", T0.AddMinutes(2));
        await AddEventAsync(S2, 30, EventKind.AiMessage, "{\"model\":\"m\",\"text\":\"x\"}", T0);

        var sessions = (await Store.ListSessionsWithUnjudgedAsync(Token)).Value;

        Assert.Equal([S2, S1], sessions);
    }

    [Fact]
    public async Task FR05_ListUnjudged_GivesTheSessionsUserMessages_InTranscriptOrder_WithTheirText()
    {
        await AddMessageAsync(S1, 30, "third", T0.AddMinutes(3));
        await AddMessageAsync(S1, 10, "first", T0.AddMinutes(1));
        await AddMessageAsync(S2, 20, "other session", T0);
        await AddEventAsync(S1, 20, EventKind.AiMessage, "{\"model\":\"m\",\"text\":\"ai\"}", T0);

        var messages = (await Store.ListUnjudgedAsync(S1, Token)).Value;

        Assert.Equal([(10L, "first", T0.AddMinutes(1)), (30L, "third", T0.AddMinutes(3))],
            messages.Select(m => (m.LineOffset, m.Text, m.Timestamp)));
        Assert.All(messages, m => Assert.Equal(S1, m.SessionId));
    }

    // A payload that is not JSON, or has no text, is listed with empty text, so it can be judged and is not listed
    // forever.
    [Fact]
    public async Task ListUnjudged_GivesAMessageWithoutReadableText_AsEmpty()
    {
        await AddEventAsync(S1, 10, EventKind.UserMessage, "not json", T0);
        await AddEventAsync(S1, 20, EventKind.UserMessage, "{\"other\":1}", T0);

        var messages = (await Store.ListUnjudgedAsync(S1, Token)).Value;

        Assert.Equal(["", ""], messages.Select(m => m.Text));
    }

    [Fact]
    public async Task FR05_MarkJudged_RemovesTheMessageFromBothLists()
    {
        await AddMessageAsync(S1, 10, "a", T0);
        await AddMessageAsync(S1, 20, "b", T0);
        var first = (await Store.ListUnjudgedAsync(S1, Token)).Value[0];

        Assert.True((await Store.MarkJudgedAsync(first.EventId, T0.AddHours(1), Token)).Value);

        Assert.Equal([20L], (await Store.ListUnjudgedAsync(S1, Token)).Value.Select(m => m.LineOffset));
        Assert.Equal($"{T0.AddHours(1):O}", await database.ScalarAsync($"SELECT chat_scanned_at FROM events WHERE id = {first.EventId};"));

        var second = (await Store.ListUnjudgedAsync(S1, Token)).Value[0];
        await Store.MarkJudgedAsync(second.EventId, T0.AddHours(1), Token);
        Assert.Empty((await Store.ListSessionsWithUnjudgedAsync(Token)).Value);
    }

    [Fact]
    public async Task MarkJudged_IsFalseForAnEventThatIsNoUserMessage()
    {
        await AddEventAsync(S1, 10, EventKind.AiMessage, "{\"model\":\"m\",\"text\":\"x\"}", T0);
        var id = (long)(await database.ScalarAsync("SELECT id FROM events;"))!;

        Assert.False((await Store.MarkJudgedAsync(id, T0, Token)).Value);
    }

    [Fact]
    public async Task FR05_ListAiEdits_GivesTheSessionsEdits_InTranscriptOrder_WithWhatTheirEventRecorded()
    {
        await AddEditAsync(S1, 30, File, "\"old\"", "new", replaceAll: true, T0.AddMinutes(3));
        await AddEditAsync(S1, 10, File, "null", "whole", replaceAll: null, T0.AddMinutes(1));
        await AddEditAsync(S2, 20, File, "\"x\"", "y", replaceAll: false, T0);

        var edits = (await Store.ListAiEditsAsync(S1, Token)).Value;

        Assert.Equal([10L, 30L], edits.Select(e => e.AiEdit.LineOffset));
        Assert.Null(edits[0].ReplacedText);
        Assert.False(edits[0].ReplaceAll);
        Assert.Equal("whole", edits[0].AiEdit.AfterText);
        Assert.Equal("old", edits[1].ReplacedText);
        Assert.True(edits[1].ReplaceAll);
    }

    [Fact]
    public async Task ReadsAndWrites_OnALockedDatabase_FailWithDatabaseBusy()
    {
        await AddMessageAsync(S1, 10, "a", T0);
        await using var holder = await database.Connections.OpenAsync(Token);
        await using var writeLock = holder.BeginTransaction(deferred: false);
        IChatScanStore shortWait = new SqliteEventStore(
            new SqliteConnectionFactory(database.DatabasePath, TimeSpan.FromMilliseconds(250)));

        var marked = await shortWait.MarkJudgedAsync(1, T0, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, marked.Error.Code);
    }

    private static CancellationToken Token => StoreDatabase.Token;

    private Task AddMessageAsync(string session, long lineOffset, string text, DateTimeOffset at) =>
        AddEventAsync(session, lineOffset, EventKind.UserMessage, $"{{\"text\":\"{text}\"}}", at);

    private async Task AddEventAsync(string session, long lineOffset, EventKind kind, string payload, DateTimeOffset at) =>
        Assert.True((await events.AddAsync(
            new NewEvent(session, lineOffset, 0, at, kind, null, database.Redact(payload)), Token)).Value);

    // As SilentCorrectionQueryTests: replaced is a JSON value ("null" for a Write); a null replaceAll leaves the field out.
    private async Task AddEditAsync(
        string session, long lineOffset, string file, string replaced, string written, bool? replaceAll, DateTimeOffset at)
    {
        var replaceAllField = replaceAll is null ? string.Empty : $",\"replace_all\":{(replaceAll.Value ? "true" : "false")}";
        var payload = $"{{\"model\":\"m\",\"tool\":\"Edit\",\"file\":\"{file}\",\"replaced\":{replaced},\"written\":\"{written}\"{replaceAllField}}}";
        Assert.True((await events.AddAsync(
            new NewEvent(session, lineOffset, 0, at, EventKind.Edit, database.Redact(file), database.Redact(payload)), Token)).Value);
        Assert.True((await aiEdits.AddAsync(
            new NewAiEdit(session, lineOffset, 0, database.Redact("m"), database.Redact(file), null, database.Redact(written), at, AiEditSource.Live),
            Token)).Value);
    }
}

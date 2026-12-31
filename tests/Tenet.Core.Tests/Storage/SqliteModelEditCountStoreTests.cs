using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// FR-26, SPEC.md §7.21: the scorecard counts AI edits captured live (`ai_edits.source = live`) in the window, of models
// with a known name, made since Tenet first saw their session; edits read by `--history` are not counted. Against a
// real temp-file database.
public sealed class SqliteModelEditCountStoreTests : IAsyncLifetime
{
    private const int WindowDays = 30;
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 14);

    private StoreDatabase database = null!;
    private SqliteAiEditStore edits = null!;
    private SqliteModelEditCountStore store = null!;
    private int line;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        edits = new SqliteAiEditStore(database.Connections);
        store = new SqliteModelEditCountStore(database.Connections);
        Assert.True((await new SqliteSessionStore(database.Connections).AddAsync(
            new NewSession(TestKeys.Session1, AiTool.ClaudeCode, database.Redact("m"), null, Now.AddDays(-60)), Token)).IsSuccess);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR26_NoEdits_IsEmpty() => Assert.Empty((await store.ListLiveAsync(Now, WindowDays, Token)).Value);

    [Fact]
    public async Task FR26_EditsReadFromHistory_AndOfAnUnknownModel_AreNotCounted()
    {
        await AddAsync("opus", Now);
        await AddAsync("opus", Now, source: AiEditSource.History);
        await AddAsync(ModelName.Unknown, Now);

        Assert.Equal([new ModelEditCount("opus", "src/a.ts", Today, 1)], (await store.ListLiveAsync(Now, WindowDays, Token)).Value);
    }

    [Fact]
    public async Task FR26_OnlyEditsInTheWindow_AreCounted_ItsFirstInstantIncluded()
    {
        await AddAsync("opus", Now.AddDays(-WindowDays).AddTicks(-1));
        await AddAsync("opus", Now.AddDays(-WindowDays));

        Assert.Equal(
            [new ModelEditCount("opus", "src/a.ts", Today.AddDays(-WindowDays), 1)],
            (await store.ListLiveAsync(Now, WindowDays, Token)).Value);
    }

    // T5.6-b3: Tenet was set up in the middle of session 2, so its first hook read the earlier edits as live too; no hook
    // could check those.
    [Fact]
    public async Task FR26_EditsFromBeforeTenetSawTheirSession_AreNotCounted()
    {
        Assert.True((await new SqliteSessionStore(database.Connections).AddAsync(
            new NewSession(TestKeys.Session2, AiTool.ClaudeCode, database.Redact("m"), null, Now.AddHours(-1)), Token)).IsSuccess);
        await AddAsync("opus", Now.AddHours(-1).AddTicks(-1), session: TestKeys.Session2);
        await AddAsync("opus", Now.AddHours(-1), session: TestKeys.Session2);
        await AddAsync("opus", Now.AddHours(-2));

        Assert.Equal([new ModelEditCount("opus", "src/a.ts", Today, 2)], (await store.ListLiveAsync(Now, WindowDays, Token)).Value);
    }

    // The day is the UTC day, so "at or after 00:00 UTC of approved_at" (T5.6-2) can be decided on it.
    [Fact]
    public async Task FR26_Edits_AreCountedPerModelFileAndUtcDay_InOrdinalOrder()
    {
        var midnight = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
        await AddAsync("opus", midnight, "src/b.ts");
        await AddAsync("opus", midnight);
        await AddAsync("opus", midnight.AddHours(3));
        await AddAsync("opus", midnight.AddTicks(-1));
        await AddAsync("opus", new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.FromHours(5)));
        await AddAsync("Opus", midnight);

        Assert.Equal(
            [
                new ModelEditCount("Opus", "src/a.ts", Today, 1),
                new ModelEditCount("opus", "src/a.ts", Today.AddDays(-1), 2),
                new ModelEditCount("opus", "src/a.ts", Today, 2),
                new ModelEditCount("opus", "src/b.ts", Today, 1),
            ],
            (await store.ListLiveAsync(Now, WindowDays, Token)).Value);
    }

    [Fact]
    public async Task FR26_AWindowBelowOneDay_IsABug_AndThrows() =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ListLiveAsync(Now, 0, Token));

    private static CancellationToken Token => StoreDatabase.Token;

    private async Task AddAsync(
        string model, DateTimeOffset at, string file = "src/a.ts", AiEditSource source = AiEditSource.Live, string session = TestKeys.Session1) =>
        Assert.True((await edits.AddAsync(
            new NewAiEdit(session, line++, 0, database.Redact(model), database.Redact(file), null, database.Redact("x"), at, source),
            Token)).Value);
}

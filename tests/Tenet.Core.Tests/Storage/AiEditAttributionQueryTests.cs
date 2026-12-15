using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IAiEditAttributionStore (SPEC.md §7.9 Details, DECISIONS W4-f T5.1-1): the AI edits of one file, from any session,
// live or history, newest first, at most the given number; against a real temp-file database.
public sealed class AiEditAttributionQueryTests : IAsyncLifetime
{
    private const string File = "src/routes/orders.ts";
    private static readonly DateTimeOffset At = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private StoreDatabase database = null!;
    private SqliteAiEditStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteAiEditStore(database.Connections);
        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { TestKeys.Session1, TestKeys.Session2 })
        {
            Assert.True((await sessions.AddAsync(
                new NewSession(id, AiTool.ClaudeCode, database.Redact("m"), null, At), Token)).IsSuccess);
        }
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR13_ListNewestByFile_IsNewestFirst_AcrossSessionsAndSources()
    {
        await AddAsync(TestKeys.Session1, 0, "model-old", File, At, AiEditSource.History);
        await AddAsync(TestKeys.Session2, 0, "model-new", File, At.AddMinutes(2), AiEditSource.Live);
        await AddAsync(TestKeys.Session1, 10, "model-mid", File, At.AddMinutes(1), AiEditSource.Live);

        var listed = await store.ListNewestByFileAsync(File, 200, Token);

        Assert.True(listed.IsSuccess);
        Assert.Equal(["model-new", "model-mid", "model-old"], listed.Value.Select(edit => edit.Model));
    }

    // Two edits stored with the same time: the one stored later counts as newer.
    [Fact]
    public async Task FR13_ListNewestByFile_SameTime_TheLaterStoredComesFirst()
    {
        await AddAsync(TestKeys.Session1, 0, "first", File, At, AiEditSource.Live);
        await AddAsync(TestKeys.Session1, 10, "second", File, At, AiEditSource.Live);

        Assert.Equal(["second", "first"], (await store.ListNewestByFileAsync(File, 200, Token)).Value.Select(edit => edit.Model));
    }

    [Fact]
    public async Task FR13_ListNewestByFile_MatchesThePathExactly()
    {
        await AddAsync(TestKeys.Session1, 0, "other-case", "src/routes/Orders.ts", At, AiEditSource.Live);
        await AddAsync(TestKeys.Session1, 10, "other-file", "src/routes/orders.tsx", At, AiEditSource.Live);
        await AddAsync(TestKeys.Session1, 20, "this-file", File, At, AiEditSource.Live);

        Assert.Equal("this-file", Assert.Single((await store.ListNewestByFileAsync(File, 200, Token)).Value).Model);
    }

    [Fact]
    public async Task FR13_ListNewestByFile_KeepsOnlyTheNewestUpToTheLimit()
    {
        for (var i = 0; i < 5; i++)
        {
            await AddAsync(TestKeys.Session1, i, $"m{i}", File, At.AddMinutes(i), AiEditSource.Live);
        }

        Assert.Equal(["m4", "m3"], (await store.ListNewestByFileAsync(File, 2, Token)).Value.Select(edit => edit.Model));
    }

    [Fact]
    public async Task ListNewestByFile_NoEditOfTheFile_IsEmpty() =>
        Assert.Empty((await store.ListNewestByFileAsync(File, 200, Token)).Value);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ListNewestByFile_ALimitBelowOne_IsABug_AndThrows(int limit) =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ListNewestByFileAsync(File, limit, Token));

    private static CancellationToken Token => StoreDatabase.Token;

    private async Task AddAsync(string sessionId, long lineOffset, string model, string file, DateTimeOffset at, AiEditSource source) =>
        Assert.True((await store.AddAsync(
            new NewAiEdit(sessionId, lineOffset, 0, database.Redact(model), database.Redact(file), null, database.Redact("x"), at, source),
            Token)).Value);
}

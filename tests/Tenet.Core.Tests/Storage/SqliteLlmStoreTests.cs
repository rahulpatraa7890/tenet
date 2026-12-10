using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// ILlmResultStore and ILlmUsageStore (SPEC.md §9.1 items 2 and 3) against a real temp-file database.
public sealed class SqliteLlmStoreTests : IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly string PromptVersion = new('a', 64);
    private static readonly string InputHash = new('b', 64);

    private StoreDatabase database = null!;
    private SqliteLlmResultStore results = null!;
    private SqliteLlmUsageStore usage = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        results = new SqliteLlmResultStore(database.Connections);
        usage = new SqliteLlmUsageStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    private static LlmResultKey Key => new("C1", PromptVersion, "small-model", InputHash);

    [Fact]
    public async Task Get_WithNothingStored_IsNull()
    {
        var found = await results.GetAsync(Key, Token);

        Assert.True(found.IsSuccess);
        Assert.Null(found.Value);
    }

    [Fact]
    public async Task Add_ThenGet_ReturnsTheStoredOutput()
    {
        var added = await results.AddAsync(new NewLlmResult(Key, database.Redact("{\"IsCorrection\":true}"), At), Token);

        Assert.True(added.Value);
        Assert.Equal("{\"IsCorrection\":true}", (await results.GetAsync(Key, Token)).Value);
        Assert.Equal(At.ToString("O", System.Globalization.CultureInfo.InvariantCulture), await database.ScalarAsync("SELECT created_at FROM llm_results;"));
    }

    // DECISIONS P2-27: a stored output that no longer validates is removed, so a new one can take its place.
    [Fact]
    public async Task Delete_RemovesOnlyThatEntry_AndANewOneCanBeAdded()
    {
        var other = Key with { InputHash = new string('d', 64) };
        await results.AddAsync(new NewLlmResult(Key, database.Redact("{\"old\":1}"), At), Token);
        await results.AddAsync(new NewLlmResult(other, database.Redact("{\"other\":1}"), At), Token);

        var deleted = await results.DeleteAsync(Key, Token);
        var added = await results.AddAsync(new NewLlmResult(Key, database.Redact("{\"new\":1}"), At), Token);

        Assert.True(deleted.Value);
        Assert.True(added.Value);
        Assert.Equal("{\"new\":1}", (await results.GetAsync(Key, Token)).Value);
        Assert.Equal("{\"other\":1}", (await results.GetAsync(other, Token)).Value);
    }

    [Fact]
    public async Task Delete_OfAMissingEntry_IsFalse()
    {
        Assert.False((await results.DeleteAsync(Key, Token)).Value);
    }

    [Fact]
    public async Task Delete_WithABadKey_IsRefusedWithoutEcho()
    {
        var deleted = await results.DeleteAsync(Key with { InputHash = "not-a-hash-secret" }, Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, deleted.Error.Code);
        Assert.DoesNotContain("not-a-hash-secret", deleted.Error.Message, StringComparison.Ordinal);
    }

    // Each part of the key separates entries: another call, prompt version, model or input is a miss.
    [Fact]
    public async Task Get_WithAnyOtherKeyPart_IsAMiss()
    {
        await results.AddAsync(new NewLlmResult(Key, database.Redact("{}"), At), Token);

        Assert.Null((await results.GetAsync(Key with { CallId = "C2" }, Token)).Value);
        Assert.Null((await results.GetAsync(Key with { PromptVersion = new string('c', 64) }, Token)).Value);
        Assert.Null((await results.GetAsync(Key with { Model = "strong-model" }, Token)).Value);
        Assert.Null((await results.GetAsync(Key with { InputHash = new string('d', 64) }, Token)).Value);
    }

    [Fact]
    public async Task Add_TheSameKeyTwice_KeepsTheFirstOutput()
    {
        await results.AddAsync(new NewLlmResult(Key, database.Redact("{\"a\":1}"), At), Token);

        var second = await results.AddAsync(new NewLlmResult(Key, database.Redact("{\"a\":2}"), At), Token);

        Assert.False(second.Value);
        Assert.Equal("{\"a\":1}", (await results.GetAsync(Key, Token)).Value);
    }

    // SPEC.md §6: hashes are plain keys checked by format; a refused value is never echoed.
    [Theory]
    [InlineData("C1", "short", "m")]
    [InlineData("C 1; DROP", null, "m")]
    [InlineData("C1", null, "")]
    public async Task Add_WithAKeyOutOfFormat_IsRefusedWithoutEchoingIt(string callId, string? hash, string model)
    {
        var key = new LlmResultKey(callId, PromptVersion, model, hash ?? InputHash);

        var added = await results.AddAsync(new NewLlmResult(key, database.Redact("{}"), At), Token);
        var found = await results.GetAsync(key, Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
        Assert.Equal(ErrorCode.KeyFormatInvalid, found.Error.Code);
        Assert.DoesNotContain("DROP", added.Error.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await database.ScalarAsync("SELECT COUNT(*) FROM llm_results;"));
    }

    [Fact]
    public async Task AddUsage_StoresEveryCount()
    {
        var row = new NewLlmUsage("C1", "small-model", new LlmTokenCounts(100, 20, 30, 40), 1234, LlmCallOutcome.Invalid, FromCache: false, At);

        var added = await usage.AddAsync(row, Token);

        Assert.True(added.IsSuccess);
        Assert.Equal(
            "C1|small-model|100|20|30|40|1234|invalid|0",
            await database.ScalarAsync("SELECT call_id || '|' || model || '|' || input_tokens || '|' || cache_read_tokens || '|' || cache_write_tokens || '|' || output_tokens || '|' || latency_ms || '|' || outcome || '|' || from_cache FROM llm_usage;"));
    }

    [Theory]
    [InlineData(LlmCallOutcome.Valid, "valid")]
    [InlineData(LlmCallOutcome.Invalid, "invalid")]
    [InlineData(LlmCallOutcome.Timeout, "timeout")]
    [InlineData(LlmCallOutcome.Failed, "failed")]
    public async Task AddUsage_StoresTheOutcomeText(LlmCallOutcome outcome, string text)
    {
        await usage.AddAsync(new NewLlmUsage("C1", "m", LlmTokenCounts.None, 0, outcome, FromCache: true, At), Token);

        Assert.Equal(text + "|1", await database.ScalarAsync("SELECT outcome || '|' || from_cache FROM llm_usage;"));
    }

    [Fact]
    public async Task AddUsage_WithACallIdOutOfFormat_IsRefused()
    {
        var added = await usage.AddAsync(new NewLlmUsage("bad id", "m", LlmTokenCounts.None, 0, LlmCallOutcome.Valid, false, At), Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, added.Error.Code);
    }

    private static CancellationToken Token => StoreDatabase.Token;
}

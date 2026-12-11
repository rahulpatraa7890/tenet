using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §9 "One learn at a time" (DECISIONS P2-22, P2-32 (f)): a lease row is taken in one BEGIN IMMEDIATE
// transaction; a live lease of another holder is not taken, a stale one is taken over; only its holder renews or
// deletes it.
public sealed class SqliteLeaseStoreTests : IAsyncLifetime
{
    private const string Learn = "learn";
    private const string First = "0f1e2d3c4b5a69788796a5b4c3d2e1f0";
    private const string Second = "1f1e2d3c4b5a69788796a5b4c3d2e1f0";
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(15);

    private StoreDatabase database = null!;
    private SqliteLeaseStore store = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        store = new SqliteLeaseStore(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Take_AFreeLease_TakesIt()
    {
        var taken = await store.TakeAsync(Learn, First, Now, Now + Lease, Token);

        Assert.True(taken.Value);
        Assert.Equal($"{First}|{Stored(Now + Lease)}", await RowAsync());
    }

    [Fact]
    public async Task Take_ALiveLeaseOfAnotherHolder_DoesNotTakeIt()
    {
        await store.TakeAsync(Learn, First, Now, Now + Lease, Token);

        var taken = await store.TakeAsync(Learn, Second, Now + TimeSpan.FromMinutes(14), Now + TimeSpan.FromMinutes(29), Token);

        Assert.False(taken.Value);
        Assert.Equal($"{First}|{Stored(Now + Lease)}", await RowAsync());
    }

    [Fact]
    public async Task Take_AStaleLease_TakesItOver()
    {
        await store.TakeAsync(Learn, First, Now, Now + Lease, Token);
        var later = Now + Lease;

        var taken = await store.TakeAsync(Learn, Second, later, later + Lease, Token);

        Assert.True(taken.Value);
        Assert.Equal($"{Second}|{Stored(later + Lease)}", await RowAsync());
    }

    [Fact]
    public async Task Renew_ByItsHolder_MovesTheExpiry()
    {
        await store.TakeAsync(Learn, First, Now, Now + Lease, Token);

        var renewed = await store.RenewAsync(Learn, First, Now + TimeSpan.FromMinutes(20), Token);

        Assert.True(renewed.Value);
        Assert.Equal($"{First}|{Stored(Now + TimeSpan.FromMinutes(20))}", await RowAsync());
    }

    [Fact]
    public async Task Renew_AfterAnotherHolderTookItOver_ChangesNothing()
    {
        await store.TakeAsync(Learn, First, Now, Now + Lease, Token);
        await store.TakeAsync(Learn, Second, Now + Lease, Now + Lease + Lease, Token);

        var renewed = await store.RenewAsync(Learn, First, Now + TimeSpan.FromMinutes(40), Token);

        Assert.False(renewed.Value);
        Assert.Equal($"{Second}|{Stored(Now + Lease + Lease)}", await RowAsync());
    }

    [Fact]
    public async Task Renew_ADeletedLease_ChangesNothing()
    {
        var renewed = await store.RenewAsync(Learn, First, Now + Lease, Token);

        Assert.False(renewed.Value);
        Assert.Null(await RowAsync());
    }

    [Fact]
    public async Task Release_ByItsHolder_DeletesTheLease()
    {
        await store.TakeAsync(Learn, First, Now, Now + Lease, Token);

        var released = await store.ReleaseAsync(Learn, First, Token);

        Assert.True(released.Value);
        Assert.Null(await RowAsync());
    }

    [Fact]
    public async Task Release_ByAnotherHolder_KeepsTheLease()
    {
        await store.TakeAsync(Learn, First, Now, Now + Lease, Token);

        var released = await store.ReleaseAsync(Learn, Second, Token);

        Assert.False(released.Value);
        Assert.NotNull(await RowAsync());
    }

    [Theory]
    [InlineData("Learn", First)]
    [InlineData("", First)]
    [InlineData(Learn, "not-a-guid")]
    [InlineData(Learn, "0F1E2D3C4B5A69788796A5B4C3D2E1F0")]
    public async Task AKeyOutOfItsFormat_IsRefused(string name, string holder)
    {
        var taken = await store.TakeAsync(name, holder, Now, Now + Lease, Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, taken.Error.Code);
        Assert.Null(await RowAsync());
    }

    [Fact]
    public async Task Take_WhileTheDatabaseIsLocked_IsDatabaseBusy()
    {
        await using var holder = await database.Connections.OpenAsync(Token);
        await using var writeLock = holder.BeginTransaction(deferred: false);
        var shortWait = new SqliteLeaseStore(new SqliteConnectionFactory(database.DatabasePath, TimeSpan.FromMilliseconds(100)));

        var taken = await shortWait.TakeAsync(Learn, First, Now, Now + Lease, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, taken.Error.Code);
    }

    private static string Stored(DateTimeOffset time) => time.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<string?> RowAsync() =>
        (string?)await database.ScalarAsync("SELECT holder || '|' || expires_at FROM leases WHERE name = 'learn';");

    private static CancellationToken Token => StoreDatabase.Token;
}

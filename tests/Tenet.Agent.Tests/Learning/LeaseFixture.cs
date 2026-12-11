using Tenet.Agent.Learning;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Tests.Learning;

/// <summary>A temp database with the lease store, a clock the test moves, and helpers to read and plant the learn lease.</summary>
internal sealed class LeaseFixture : IDisposable
{
    public const string OtherHolder = "ffffffffffffffffffffffffffffffff";

    private LeaseFixture(AgentTestDatabase database)
    {
        Database = database;
        Store = new SqliteLeaseStore(database.Connections);
    }

    public AgentTestDatabase Database { get; }

    public SqliteLeaseStore Store { get; }

    public MovableClock Clock { get; } = new(AgentTestDatabase.Now);

    public static async Task<LeaseFixture> CreateAsync() => new(await AgentTestDatabase.CreateAsync());

    public LearnLease NewLease() => LearnLease.Create(Store, Clock);

    /// <summary>The learn lease as "holder|expires_at", or null when none is held.</summary>
    public async Task<string?> RowAsync() =>
        (await Database.RowsAsync("SELECT holder || '|' || expires_at FROM leases WHERE name = 'learn';")).SingleOrDefault();

    /// <summary>Another run's lease, live until <paramref name="expiresAt"/>.</summary>
    public async Task PlantOtherAsync(DateTimeOffset expiresAt) =>
        Assert.True((await Store.TakeAsync(LearnLease.Name, OtherHolder, DateTimeOffset.MinValue, expiresAt, TestContext.Current.CancellationToken)).Value);

    public static string Stored(DateTimeOffset time) => time.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    public void Dispose() => Database.Dispose();

    internal sealed class MovableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}

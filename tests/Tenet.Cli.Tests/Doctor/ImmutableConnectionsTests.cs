using Microsoft.Data.Sqlite;
using Tenet.Cli.Doctor;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Doctor;

// SPEC.md §7.14 (R-SEC-6): the rule-health check of doctor reads the database through ImmutableConnections, so every
// connection it opens is read-only and immutable: a write fails, and a store read changes no byte and leaves no -wal or
// -shm file.
public sealed class ImmutableConnectionsTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("tenet-tests-immutable-").FullName;

    private string DatabasePath => Path.Combine(folder, "tenet.db");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task FR20_EveryConnection_IsReadOnly()
    {
        await MigrateAsync();
        var connections = new ImmutableConnections(new SqliteConnectionFactory(DatabasePath));

        foreach (var open in new Func<CancellationToken, Task<SqliteConnection>>[]
                 { connections.OpenAsync, connections.OpenWithoutJournalChangeAsync, connections.OpenImmutableAsync })
        {
            await using var connection = await open(Token);
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE written (a);";
            await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(Token));
        }
    }

    [Fact]
    public async Task FR20_AHealthRead_ChangesNoByte_AndLeavesNoJournalFile()
    {
        await MigrateAsync();
        var before = await File.ReadAllBytesAsync(DatabasePath, Token);

        var read = await new SqliteRuleHealthStore(new ImmutableConnections(new SqliteConnectionFactory(DatabasePath)))
            .ListHealthAsync(DateTimeOffset.UtcNow, 30, 10, Token);

        Assert.True(read.IsSuccess);
        Assert.Equal(before, await File.ReadAllBytesAsync(DatabasePath, Token));
        Assert.Equal(["tenet.db"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    private async Task MigrateAsync()
    {
        var runner = new MigrationRunner(new SqliteConnectionFactory(DatabasePath), new SystemClock(), TenetMigrations.CreateReader().Read());
        Assert.True((await runner.MigrateAsync(Token)).IsSuccess);
    }
}

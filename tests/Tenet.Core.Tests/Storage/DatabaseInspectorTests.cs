using Microsoft.Data.Sqlite;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §7.14: doctor checks that the database opens, its schema is current and WAL mode is on, and changes nothing.
public sealed class DatabaseInspectorTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task FR20_MigratedDatabase_ReportsItsVersionAndWal()
    {
        await MigrateAsync();

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(TenetMigrations.CreateReader().Read().Count, state.Value.SchemaVersion);
        Assert.Equal("wal", state.Value.JournalMode);
    }

    // Read only: the file's bytes stay the same and no other file is left beside it.
    [Fact]
    public async Task FR20_Inspect_ChangesNothing()
    {
        await MigrateAsync();
        var folder = Path.GetDirectoryName(temp.DatabasePath)!;
        var filesBefore = Directory.GetFiles(folder).Order().ToList();
        var bytesBefore = await File.ReadAllBytesAsync(temp.DatabasePath, Token);

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(filesBefore, Directory.GetFiles(folder).Order().ToList());
        Assert.Equal(bytesBefore, await File.ReadAllBytesAsync(temp.DatabasePath, Token));
    }

    [Fact]
    public async Task FR20_DatabaseInRollbackJournalMode_ReportsThatMode_AndKeepsIt()
    {
        await MigrateAsync();
        Assert.Equal("delete", await ScalarAsync("PRAGMA journal_mode=DELETE;"));

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal("delete", state.Value.JournalMode);
        Assert.Equal("delete", await ScalarAsync("PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task FR20_SqliteFileWithoutSchemaVersion_IsVersionZero()
    {
        await ScalarAsync("CREATE TABLE other (id INTEGER);");

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(0, state.Value.SchemaVersion);
    }

    [Fact]
    public async Task FR20_FileThatIsNotADatabase_IsDatabaseInvalid()
    {
        await File.WriteAllTextAsync(temp.DatabasePath, "this is not a database, only text long enough to fill a header page", Token);

        var state = await Inspector().InspectAsync(Token);

        Assert.False(state.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseInvalid, state.Error.Code);
    }

    [Fact]
    public async Task FR20_MissingFile_IsFileNotFound_AndIsNotCreated()
    {
        var state = await Inspector().InspectAsync(Token);

        Assert.False(state.IsSuccess);
        Assert.Equal(ErrorCode.FileNotFound, state.Error.Code);
        Assert.False(File.Exists(temp.DatabasePath));
    }

    [Fact]
    public async Task OpenExistingAsync_DoesNotCreateAMissingFile()
    {
        await Assert.ThrowsAsync<SqliteException>(() => new SqliteConnectionFactory(temp.DatabasePath).OpenExistingAsync(Token));

        Assert.False(File.Exists(temp.DatabasePath));
    }

    private DatabaseInspector Inspector() => new(new SqliteConnectionFactory(temp.DatabasePath));

    private async Task MigrateAsync()
    {
        var runner = new MigrationRunner(
            new SqliteConnectionFactory(temp.DatabasePath), new FakeClock(DateTimeOffset.UnixEpoch), TenetMigrations.CreateReader().Read());
        var migrated = await runner.MigrateAsync(Token);
        Assert.True(migrated.IsSuccess);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await new SqliteConnectionFactory(temp.DatabasePath).OpenWithoutJournalChangeAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Token);
    }
}

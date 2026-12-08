using Microsoft.Data.Sqlite;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §7.14: doctor checks that the database opens, its schema is current and WAL mode is on, and changes nothing,
// not even a database planted by the repository with a hot WAL or a hot rollback journal (T1.16 security review).
public sealed class DatabaseInspectorTests : IDisposable
{
    private readonly TempDatabaseFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Folder => Path.GetDirectoryName(temp.DatabasePath)!;

    public void Dispose() => temp.Dispose();

    [Fact]
    public async Task FR20_MigratedDatabase_ReportsItsVersionAndWal()
    {
        await MigrateAsync();

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(TenetMigrations.CreateReader().Read().Count, state.Value.SchemaVersion);
        Assert.True(state.Value.WalMode);
    }

    // The bytes and the set of files stay the same.
    [Fact]
    public async Task FR20_Inspect_ChangesNothing()
    {
        await MigrateAsync();
        var before = Snapshot();

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(before, Snapshot());
    }

    // A read-write open would checkpoint the WAL into the main file and delete it, and report the WAL's version.
    [Fact]
    public async Task FR20_HotWal_IsNeitherCheckpointedNorRead()
    {
        HotDatabase.WithHotWal(temp.DatabasePath);
        var before = Snapshot();
        Assert.Contains(temp.DatabasePath + "-wal", before.Keys);

        var state = await Inspector().InspectAsync(Token);

        Assert.Equal(before, Snapshot());
        Assert.True(!state.IsSuccess || state.Value.SchemaVersion != HotDatabase.VersionInWal);
    }

    // A read-write open would roll the journal back into the main file and delete it.
    [Fact]
    public async Task FR20_HotJournal_IsNotRolledBack()
    {
        HotDatabase.WithHotJournal(temp.DatabasePath);
        var before = Snapshot();
        Assert.Contains(temp.DatabasePath + "-journal", before.Keys);

        await Inspector().InspectAsync(Token);

        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task FR20_DatabaseInRollbackJournalMode_IsNotWal_AndKeepsItsMode()
    {
        await MigrateAsync();
        Assert.Equal("delete", await ScalarAsync("PRAGMA journal_mode=DELETE;"));
        var before = Snapshot();

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.False(state.Value.WalMode);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task FR20_SqliteFileWithoutSchemaVersion_IsVersionZero()
    {
        await ScalarAsync("CREATE TABLE other (id INTEGER);");

        var state = await Inspector().InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(0, state.Value.SchemaVersion);
    }

    [Theory]
    [InlineData("this is not a database, only text long enough to fill a header page of a SQLite file, and more")]
    [InlineData("SQLite format")]
    [InlineData("")]
    public async Task FR20_FileThatIsNotADatabase_IsDatabaseInvalid(string content)
    {
        await File.WriteAllTextAsync(temp.DatabasePath, content, Token);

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
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task OpenImmutableAsync_DoesNotCreateAMissingFile()
    {
        await Assert.ThrowsAsync<SqliteException>(() => new SqliteConnectionFactory(temp.DatabasePath).OpenImmutableAsync(Token));

        Assert.Empty(Directory.GetFiles(Folder));
    }

    // SPEC.md §5.7 (owner decision 2026-11-26): a trigger or view in a planted database cannot call functions.
    [Fact]
    public async Task EveryConnection_HasTrustedSchemaOff()
    {
        await MigrateAsync();
        var factory = new SqliteConnectionFactory(temp.DatabasePath);

        foreach (var connection in new[]
        {
            await factory.OpenAsync(Token), await factory.OpenWithoutJournalChangeAsync(Token), await factory.OpenImmutableAsync(Token),
        })
        {
            await using (connection)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA trusted_schema;";
                Assert.Equal(0L, await command.ExecuteScalarAsync(Token));
            }
        }
    }

    // The immutable connection names the file by URI, so characters a URI gives a meaning to (a "C# projects" folder)
    // must still name the same file: `a%41b` is not `aAb`, and `%2E%2E` is not the parent folder.
    [Theory]
    [InlineData("C# projects")]
    [InlineData("100% done")]
    [InlineData("a%41b")]
    [InlineData("%2E%2E")]
    [InlineData("x+y [a] {b} ~'!")]
    [InlineData("a&b=c;d")]
    [InlineData("Zoë 日本")]
    public async Task FR20_DatabaseInAFolderWithUriCharacters_IsRead(string folderName)
    {
        var folder = Path.Combine(Folder, folderName);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "tenet.db");
        var migrated = await new MigrationRunner(
            new SqliteConnectionFactory(path), new FakeClock(DateTimeOffset.UnixEpoch), TenetMigrations.CreateReader().Read()).MigrateAsync(Token);
        Assert.True(migrated.IsSuccess);

        var state = await new DatabaseInspector(path, new SqliteConnectionFactory(path)).InspectAsync(Token);

        Assert.True(state.IsSuccess, state.IsSuccess ? null : state.Error.Message);
        Assert.Equal(TenetMigrations.CreateReader().Read().Count, state.Value.SchemaVersion);
    }

    private DatabaseInspector Inspector() => new(temp.DatabasePath, new SqliteConnectionFactory(temp.DatabasePath));

    private Dictionary<string, string> Snapshot() =>
        Directory.GetFiles(Folder).ToDictionary(file => file, file => Convert.ToBase64String(File.ReadAllBytes(file)));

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

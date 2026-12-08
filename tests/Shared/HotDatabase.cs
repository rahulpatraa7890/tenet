using Microsoft.Data.Sqlite;

namespace Tenet.Tests.Shared;

/// <summary>
/// Plants a database "not closed cleanly", as a repository could commit one (T1.16 security review): the files are
/// copied while another connection still holds uncommitted or uncheckpointed work, so the copy has a hot WAL or a hot
/// rollback journal that the next read-write open would checkpoint or roll back into the database file.
/// </summary>
internal static class HotDatabase
{
    /// <summary>The schema version stored only in the WAL, so a reader that applies the WAL reports it.</summary>
    public const int VersionInWal = 999;

    /// <summary>
    /// Writes <paramref name="databasePath"/> with a <c>-wal</c> file holding a <c>schema_version</c> table and row
    /// (<see cref="VersionInWal"/>) that the main file does not have yet.
    /// </summary>
    public static void WithHotWal(string databasePath)
    {
        var source = Source(databasePath);
        using (var connection = Open(source))
        {
            Execute(connection, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
            Execute(connection, "CREATE TABLE schema_version (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);");
            Execute(connection, $"INSERT INTO schema_version VALUES ({VersionInWal}, '2026-11-26T00:00:00.0000000+00:00');");
            File.Copy(source, databasePath);
            File.Copy(source + "-wal", databasePath + "-wal");
        }

        DeleteSource(source);
    }

    /// <summary>
    /// Writes <paramref name="databasePath"/> in the middle of a transaction: some changed pages are already in the main
    /// file and the <c>-journal</c> file holds the pages to restore.
    /// </summary>
    public static void WithHotJournal(string databasePath)
    {
        var source = Source(databasePath);
        using (var connection = Open(WithoutLocks(source)))
        {
            Execute(connection, "PRAGMA journal_mode=DELETE; PRAGMA cache_size=1;");
            Execute(connection, "CREATE TABLE schema_version (version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);");
            Execute(connection, "CREATE TABLE filler (id INTEGER PRIMARY KEY, text TEXT NOT NULL);");
            Execute(connection, "INSERT INTO schema_version VALUES (1, '2026-11-26T00:00:00.0000000+00:00');");
            Execute(connection, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 400) INSERT INTO filler SELECT i, printf('%.500d', i) FROM n;");
            Execute(connection, "BEGIN; UPDATE filler SET text = printf('%.500d', id + 1); UPDATE schema_version SET version = 2;");
            File.Copy(source, databasePath);
            File.Copy(source + "-journal", databasePath + "-journal");
            Execute(connection, "ROLLBACK;");
        }

        DeleteSource(source);
    }

    private static string Source(string databasePath) =>
        Path.Combine(Path.GetDirectoryName(databasePath)!, "hot-source-" + Guid.NewGuid().ToString("N") + ".db");

    // File.Copy holds a shared flock() on the file it reads. On macOS that conflicts with the fcntl() lock SQLite holds
    // on the source in the middle of its transaction, so the copy fails; on Linux the two kinds of lock are independent.
    // The source is opened through SQLite's "unix-none" VFS, which takes no locks; nothing else ever opens that file.
    private static string WithoutLocks(string path) =>
        OperatingSystem.IsWindows() ? path : new Uri(path).AbsoluteUri + "?vfs=unix-none";

    private static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void DeleteSource(string source)
    {
        foreach (var file in new[] { source, source + "-wal", source + "-shm", source + "-journal" })
        {
            File.Delete(file);
        }
    }
}

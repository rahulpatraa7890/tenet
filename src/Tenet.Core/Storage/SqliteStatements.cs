using Microsoft.Data.Sqlite;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>Runs one store statement with bound parameters (S-5: SQL is never string-built from values).</summary>
internal static class SqliteStatements
{
    // SQLite's primary result codes for "another connection holds the lock".
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    private static readonly Error Busy = new(
        ErrorCode.DatabaseBusy, "The Tenet database is locked by another process; nothing was read or written.");

    /// <summary>
    /// Runs one write statement (an <c>INSERT … ON CONFLICT DO NOTHING</c> or a guarded <c>UPDATE</c>) in its own short
    /// transaction, started with <c>BEGIN IMMEDIATE</c> so the write lock is taken before the statement (R-PERF-5, SPEC.md
    /// §5.7). True when it changed a row, false when it changed none (the key was already stored, or the guard failed).
    /// A database still locked by another process after the busy timeout is the expected failure
    /// <see cref="ErrorCode.DatabaseBusy"/> (SPEC.md §6).
    /// </summary>
    public static Task<Result<bool>> WriteOneAsync(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken) =>
        InTransactionAsync(
            connections,
            async transaction =>
            {
                var stored = await ExecuteAsync(transaction, sql, parameters, cancellationToken).ConfigureAwait(false) > 0;
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Result<bool>.Success(stored);
            },
            cancellationToken);

    /// <summary>
    /// Runs <paramref name="work"/> in one short transaction started with <c>BEGIN IMMEDIATE</c>, so the write lock is
    /// taken before its first statement and no other writer can make its view stale part-way (R-PERF-5, SPEC.md
    /// §5.7). <paramref name="work"/> commits; anything it does not commit is rolled back. A database still locked by
    /// another process after the busy timeout is the expected failure <see cref="ErrorCode.DatabaseBusy"/> (SPEC.md §6).
    /// </summary>
    public static Task<Result<T>> InTransactionAsync<T>(
        ISqliteConnectionFactory connections,
        Func<SqliteTransaction, Task<Result<T>>> work,
        CancellationToken cancellationToken) =>
        BusyAsFailureAsync(async () =>
        {
            await using var connection = await connections.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);
            return await work(transaction).ConfigureAwait(false);
        });

    /// <summary>Runs one statement inside <paramref name="transaction"/> and returns the number of rows it changed.</summary>
    public static async Task<int> ExecuteAsync(
        SqliteTransaction transaction,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken)
    {
        await using var command = Command(transaction.Connection!, sql, parameters);
        command.Transaction = transaction;
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one statement inside <paramref name="transaction"/> and returns the first column of its first row (for
    /// example an <c>INSERT … RETURNING id</c>), or null when it returns no row.
    /// </summary>
    public static async Task<object?> ScalarAsync(
        SqliteTransaction transaction,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken)
    {
        await using var command = Command(transaction.Connection!, sql, parameters);
        command.Transaction = transaction;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs one query inside <paramref name="transaction"/> and maps its first row, or returns null when it finds none.</summary>
    public static async Task<T?> ReadFirstAsync<T>(
        SqliteTransaction transaction,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        Func<SqliteDataReader, T> map,
        CancellationToken cancellationToken)
        where T : class
    {
        await using var command = Command(transaction.Connection!, sql, parameters);
        command.Transaction = transaction;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? map(reader) : null;
    }

    // Covers the whole call, including opening the connection: its journal_mode pragma can find the database locked.
    private static async Task<Result<T>> BusyAsFailureAsync<T>(Func<Task<Result<T>>> run)
    {
        try
        {
            return await run().ConfigureAwait(false);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is SqliteBusy or SqliteLocked)
        {
            return Result<T>.Failure(Busy);
        }
    }

    /// <summary>Runs a query that finds at most one row; null when it finds none.</summary>
    public static async Task<Result<T?>> ReadSingleAsync<T>(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        Func<SqliteDataReader, T> map,
        CancellationToken cancellationToken)
        where T : class
    {
        var rows = await ReadAsync(connections, sql, parameters, map, cancellationToken).ConfigureAwait(false);
        return rows.IsSuccess ? Result<T?>.Success(rows.Value.SingleOrDefault()) : Result<T?>.Failure(rows.Error);
    }

    /// <summary>Runs one query outside any transaction and maps every row; a locked database is DatabaseBusy.</summary>
    public static Task<Result<IReadOnlyList<T>>> ReadAsync<T>(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        Func<SqliteDataReader, T> map,
        CancellationToken cancellationToken) =>
        BusyAsFailureAsync(() => ReadAllAsync(connections, sql, parameters, map, cancellationToken));

    private static async Task<Result<IReadOnlyList<T>>> ReadAllAsync<T>(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        Func<SqliteDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(map(reader));
        }

        return Result<IReadOnlyList<T>>.Success(rows);
    }

    /// <summary>The string in column <paramref name="ordinal"/>, or null when it is NULL.</summary>
    public static string? GetStringOrNull(this SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static SqliteCommand Command(
        SqliteConnection connection, string sql, IReadOnlyList<(string Name, object? Value)> parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}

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
    /// Runs one <c>INSERT … ON CONFLICT DO NOTHING RETURNING 1</c> in its own short transaction, started with
    /// <c>BEGIN IMMEDIATE</c> so the write lock is taken before the statement (R-PERF-5, SPEC.md §5.7). True when the
    /// row was stored, false when a row with the same key was already there. A database still locked by another
    /// process after the busy timeout is the expected failure <see cref="ErrorCode.DatabaseBusy"/> (SPEC.md §6).
    /// </summary>
    public static Task<Result<bool>> InsertAsync(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken) =>
        BusyAsFailureAsync(() => InsertInTransactionAsync(connections, sql, parameters, cancellationToken));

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

    private static async Task<Result<bool>> InsertInTransactionAsync(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction(deferred: false);
        await using var command = Command(connection, sql, parameters);
        command.Transaction = transaction;

        var stored = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<bool>.Success(stored);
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

using Microsoft.Data.Sqlite;

namespace Tenet.Core.Storage;

/// <summary>Runs one store statement with bound parameters (S-5: SQL is never string-built from values).</summary>
internal static class SqliteStatements
{
    /// <summary>
    /// Runs one write in its own short transaction, started with <c>BEGIN IMMEDIATE</c> so the write lock is taken
    /// before the statement (R-PERF-5, SPEC.md §5.7), and returns the first value it yields, or null when none.
    /// </summary>
    public static async Task<object?> WriteAsync(
        ISqliteConnectionFactory connections,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters,
        CancellationToken cancellationToken)
    {
        await using var connection = await connections.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction(deferred: false);
        await using var command = Command(connection, sql, parameters);
        command.Transaction = transaction;

        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return value;
    }

    /// <summary>Runs one query outside any transaction and maps every row.</summary>
    public static async Task<IReadOnlyList<T>> ReadAsync<T>(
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

        return rows;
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

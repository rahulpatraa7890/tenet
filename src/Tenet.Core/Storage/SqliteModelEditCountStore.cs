using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The live AI edit counts over <c>ai_edits</c> behind <see cref="IModelEditCountStore"/> (R-PAT-4; ARCHITECTURE.md §5).
/// Stored times are UTC "O" text, so text order is time order and the first ten characters are the UTC day.
/// </summary>
public sealed class SqliteModelEditCountStore : IModelEditCountStore
{
    private const string DayFormat = "yyyy-MM-dd";

    // Internal so a test can check its query plan (index note in ModelEditCountQueryPlanTests).
    internal const string CountQuery =
        """
        SELECT e.model, e.file, substr(e.ts, 1, 10) AS day, COUNT(*)
        FROM ai_edits AS e
        JOIN sessions AS s ON s.id = e.session_id
        WHERE e.source = $source AND e.ts >= $since AND e.model <> $unknown AND e.ts >= s.started_at
        GROUP BY e.model, e.file, day;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteModelEditCountStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ModelEditCount>>> ListLiveAsync(
        DateTimeOffset now, int windowDays, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(windowDays, 1);
        var read = await SqliteStatements.ReadAsync(
            connections,
            CountQuery,
            [
                ("$source", ColumnValues.AiEditSource.ToText(AiEditSource.Live)),
                ("$since", StoredTime.ToText(now.AddDays(-windowDays))),
                ("$unknown", ModelName.Unknown),
            ],
            reader => new ModelEditCount(
                reader.GetString(0),
                reader.GetString(1),
                DateOnly.ParseExact(reader.GetString(2), DayFormat, CultureInfo.InvariantCulture),
                reader.GetInt32(3)),
            cancellationToken).ConfigureAwait(false);

        // SQLite compares UTF-8 bytes, which differs from UTF-16 ordinal order above U+FFFF, so the order is set here.
        return read.IsSuccess
            ? Result<IReadOnlyList<ModelEditCount>>.Success(
            [
                .. read.Value
                    .OrderBy(count => count.Model, StringComparer.Ordinal)
                    .ThenBy(count => count.File, StringComparer.Ordinal)
                    .ThenBy(count => count.Day),
            ])
            : read;
    }
}

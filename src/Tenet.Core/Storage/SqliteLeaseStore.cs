using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>leases</c> table behind <see cref="ILeaseStore"/> (R-PAT-4). Stored times are UTC "O" text, so text order is time order.</summary>
public sealed class SqliteLeaseStore : ILeaseStore
{
    private const string Take =
        """
        INSERT INTO leases (name, holder, expires_at) VALUES ($name, $holder, $expires_at)
        ON CONFLICT (name) DO UPDATE SET holder = excluded.holder, expires_at = excluded.expires_at
        WHERE leases.expires_at <= $now;
        """;

    private const string Renew = "UPDATE leases SET expires_at = $expires_at WHERE name = $name AND holder = $holder;";

    private const string Release = "DELETE FROM leases WHERE name = $name AND holder = $holder;";

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteLeaseStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> TakeAsync(
        string name, string holder, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        WriteAsync(
            name,
            holder,
            Take,
            [("$name", name), ("$holder", holder), ("$expires_at", StoredTime.ToText(expiresAt)), ("$now", StoredTime.ToText(now))],
            cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> RenewAsync(string name, string holder, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        WriteAsync(
            name, holder, Renew, [("$name", name), ("$holder", holder), ("$expires_at", StoredTime.ToText(expiresAt))], cancellationToken);

    /// <inheritdoc />
    public Task<Result<bool>> ReleaseAsync(string name, string holder, CancellationToken cancellationToken) =>
        WriteAsync(name, holder, Release, [("$name", name), ("$holder", holder)], cancellationToken);

    private Task<Result<bool>> WriteAsync(
        string name, string holder, string sql, IReadOnlyList<(string Name, object? Value)> parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(holder);
        if ((KeyFormat.CheckLeaseName(name) ?? KeyFormat.CheckLeaseHolder(holder)) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(connections, sql, parameters, cancellationToken);
    }
}

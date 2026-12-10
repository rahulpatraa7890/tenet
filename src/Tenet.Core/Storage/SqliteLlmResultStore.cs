using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>llm_results</c> table behind <see cref="ILlmResultStore"/> (R-PAT-4).</summary>
public sealed class SqliteLlmResultStore : ILlmResultStore
{
    private const string Select =
        """
        SELECT output_json FROM llm_results
        WHERE call_id = $call_id AND prompt_version = $prompt_version AND model = $model AND input_hash = $input_hash;
        """;

    private const string Insert =
        """
        INSERT INTO llm_results (call_id, prompt_version, model, input_hash, output_json, created_at)
        VALUES ($call_id, $prompt_version, $model, $input_hash, $output_json, $created_at)
        ON CONFLICT DO NOTHING;
        """;

    private const string Delete =
        """
        DELETE FROM llm_results
        WHERE call_id = $call_id AND prompt_version = $prompt_version AND model = $model AND input_hash = $input_hash;
        """;

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteLlmResultStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public async Task<Result<string?>> GetAsync(LlmResultKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Check(key) is { } invalid)
        {
            return Result<string?>.Failure(invalid);
        }

        var rows = await SqliteStatements.ReadAsync(connections, Select, KeyParameters(key), reader => reader.GetString(0), cancellationToken)
            .ConfigureAwait(false);
        return rows.IsSuccess ? Result<string?>.Success(rows.Value.SingleOrDefault()) : Result<string?>.Failure(rows.Error);
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewLlmResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (Check(result.Key) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(
            connections,
            Insert,
            [
                .. KeyParameters(result.Key),
                ("$output_json", result.OutputJson.Value),
                ("$created_at", StoredTime.ToText(result.CreatedAt)),
            ],
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<bool>> DeleteAsync(LlmResultKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Check(key) is { } invalid
            ? Task.FromResult(Result<bool>.Failure(invalid))
            : SqliteStatements.WriteOneAsync(connections, Delete, KeyParameters(key), cancellationToken);
    }

    private static Error? Check(LlmResultKey key) =>
        KeyFormat.CheckCallId(key.CallId)
        ?? KeyFormat.CheckSha256(key.PromptVersion, "prompt version")
        ?? KeyFormat.CheckModelName(key.Model)
        ?? KeyFormat.CheckSha256(key.InputHash, "input hash");

    private static (string Name, object? Value)[] KeyParameters(LlmResultKey key) =>
    [
        ("$call_id", key.CallId),
        ("$prompt_version", key.PromptVersion),
        ("$model", key.Model),
        ("$input_hash", key.InputHash),
    ];
}

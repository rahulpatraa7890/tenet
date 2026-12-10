using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>The <c>llm_usage</c> table behind <see cref="ILlmUsageStore"/> (R-PAT-4).</summary>
public sealed class SqliteLlmUsageStore : ILlmUsageStore
{
    private const string Insert =
        """
        INSERT INTO llm_usage (call_id, model, input_tokens, cache_read_tokens, cache_write_tokens, output_tokens,
                               latency_ms, outcome, from_cache, at)
        VALUES ($call_id, $model, $input_tokens, $cache_read_tokens, $cache_write_tokens, $output_tokens,
                $latency_ms, $outcome, $from_cache, $at);
        """;

    private static readonly EnumColumn<LlmCallOutcome> Outcomes = new(
        (LlmCallOutcome.Valid, "valid"),
        (LlmCallOutcome.Invalid, "invalid"),
        (LlmCallOutcome.Timeout, "timeout"),
        (LlmCallOutcome.Failed, "failed"));

    private readonly ISqliteConnectionFactory connections;

    /// <summary>Creates a store over the database that <paramref name="connections"/> opens.</summary>
    public SqliteLlmUsageStore(ISqliteConnectionFactory connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        this.connections = connections;
    }

    /// <inheritdoc />
    public Task<Result<bool>> AddAsync(NewLlmUsage usage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(usage);
        if ((KeyFormat.CheckCallId(usage.CallId) ?? KeyFormat.CheckModelName(usage.Model)) is { } invalid)
        {
            return Task.FromResult(Result<bool>.Failure(invalid));
        }

        return SqliteStatements.WriteOneAsync(
            connections,
            Insert,
            [
                ("$call_id", usage.CallId),
                ("$model", usage.Model),
                ("$input_tokens", usage.Tokens.Input),
                ("$cache_read_tokens", usage.Tokens.CacheRead),
                ("$cache_write_tokens", usage.Tokens.CacheWrite),
                ("$output_tokens", usage.Tokens.Output),
                ("$latency_ms", usage.LatencyMs),
                ("$outcome", Outcomes.ToText(usage.Outcome)),
                ("$from_cache", usage.FromCache ? 1 : 0),
                ("$at", StoredTime.ToText(usage.At)),
            ],
            cancellationToken);
    }
}

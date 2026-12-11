using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// Counts the usage rows one learn run writes, for its cost line (SPEC.md §9.1 item 3; DECISIONS P2-32 (b); R-PAT-7
/// Decorator). Only rows the store accepted are counted. One instance per run.
/// </summary>
public sealed class LlmUsageTally : ILlmUsageStore
{
    private readonly ILlmUsageStore inner;
    private readonly Lock gate = new();
    private LlmUsageTotals totals = new(0, 0, LlmTokenCounts.None);

    /// <summary>Counts what is added to <paramref name="inner"/>.</summary>
    public LlmUsageTally(ILlmUsageStore inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        this.inner = inner;
    }

    /// <summary>The usage counted so far.</summary>
    public LlmUsageTotals Totals
    {
        get
        {
            lock (gate)
            {
                return totals;
            }
        }
    }

    /// <inheritdoc />
    public async Task<Result<bool>> AddAsync(NewLlmUsage usage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var added = await inner.AddAsync(usage, cancellationToken).ConfigureAwait(false);
        if (added.IsSuccess)
        {
            lock (gate)
            {
                var tokens = totals.Tokens;
                totals = new LlmUsageTotals(
                    totals.CallsMade + (usage.FromCache ? 0 : 1),
                    totals.FromCache + (usage.FromCache ? 1 : 0),
                    new LlmTokenCounts(
                        tokens.Input + usage.Tokens.Input,
                        tokens.CacheRead + usage.Tokens.CacheRead,
                        tokens.CacheWrite + usage.Tokens.CacheWrite,
                        tokens.Output + usage.Tokens.Output));
            }
        }

        return added;
    }
}

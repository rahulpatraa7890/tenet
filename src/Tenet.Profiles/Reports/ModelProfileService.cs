using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Profiles.Reports;

/// <summary>
/// The model profiles of <c>tenet profiles</c> (SPEC.md §7.9 Details; FR-13; DECISIONS W4-f T5.2-2 … T5.2-4, T5.2-7 …
/// T5.2-9): the breaks, fixes and last seen time per model and rule over the last <c>rules.health_window_days</c> days, as
/// one block per model, optionally only the model named exactly. Every rule id with a break is kept, whatever its rule
/// file says now (T5.2-8), so no rule file is read. Fails with the store's error, DatabaseBusy among them.
/// </summary>
public sealed class ModelProfileService
{
    private readonly IModelProfileStore? store;
    private readonly IClock clock;
    private readonly int windowDays;

    /// <summary>
    /// Reads <paramref name="store"/>, null when the repository has no database yet (no data; it is not created), over
    /// the <paramref name="windowDays"/> days up to <paramref name="clock"/>'s now.
    /// </summary>
    public ModelProfileService(IModelProfileStore? store, IClock clock, int windowDays)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(windowDays, 1);
        this.store = store;
        this.clock = clock;
        this.windowDays = windowDays;
    }

    /// <summary>The report, every model's block, or only <paramref name="model"/>'s (an exact, ordinal match) when given.</summary>
    public async Task<Result<ModelProfileReport>> ReportAsync(string? model, CancellationToken cancellationToken)
    {
        if (store is null)
        {
            return Result<ModelProfileReport>.Success(new ModelProfileReport(windowDays, []));
        }

        var rows = await store.ListAsync(clock.UtcNow, windowDays, cancellationToken).ConfigureAwait(false);
        if (!rows.IsSuccess)
        {
            return Result<ModelProfileReport>.Failure(rows.Error);
        }

        // The store returns the rows ordered by model, then rule id, so a block is a run of one model's rows.
        var blocks = rows.Value
            .Where(row => model is null || string.Equals(row.Model, model, StringComparison.Ordinal))
            .GroupBy(row => row.Model, StringComparer.Ordinal)
            .Select(group => new ModelProfile(group.Key, [.. group]))
            .ToList();
        return Result<ModelProfileReport>.Success(new ModelProfileReport(windowDays, blocks));
    }
}

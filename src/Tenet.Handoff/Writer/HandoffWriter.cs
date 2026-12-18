using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Handoff.Writer;

/// <summary>
/// Renders <c>.tenet/HANDOFF.md</c> from the <c>handoffs</c> table and writes it (SPEC.md §5.6, §7.10; FR-14; DECISIONS
/// W4-f T5.4-2 … T5.4-5): every session whose handoff was updated in the last 7 days, newest first, whatever its status,
/// with its tool word and model from the session, read in one query of at most <see cref="HandoffText.MaxSections"/>
/// rows (more could never fit in the file). Every stored text is redacted again before it is rendered (R-SEC-1), and the
/// text is escaped and capped by <see cref="HandoffText"/>. The file is written through <see cref="IGuardedFiles"/>: a
/// temporary file in the same folder, then a move; a link at <c>.tenet</c> or at the file is refused (SPEC.md §5.7,
/// R-SEC-6, R-SEC-17). No lock: a rare stale section from a parallel hook is fixed by that session's next hook (T5.4-4).
/// </summary>
public sealed class HandoffWriter : IHandoffWriter
{
    /// <summary>How long a session stays in the file after its last update (SPEC.md §5.6).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    private readonly string repositoryRoot;
    private readonly IHandoffStore handoffs;
    private readonly IGuardedFiles files;
    private readonly IRedactor redactor;
    private readonly IClock clock;

    /// <summary>Creates the writer of the HANDOFF.md of the repository at <paramref name="repositoryRoot"/>.</summary>
    public HandoffWriter(string repositoryRoot, IHandoffStore handoffs, IGuardedFiles files, IRedactor redactor, IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(handoffs);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        this.repositoryRoot = repositoryRoot;
        this.handoffs = handoffs;
        this.files = files;
        this.redactor = redactor;
        this.clock = clock;
    }

    /// <inheritdoc />
    public async Task<Result<string>> RenderAsync(CancellationToken cancellationToken)
    {
        var rows = await handoffs.ListUpdatedSinceAsync(clock.UtcNow - Window, HandoffText.MaxSections, cancellationToken).ConfigureAwait(false);
        if (!rows.IsSuccess)
        {
            return Result<string>.Failure(rows.Error);
        }

        // Lazy: a row is redacted only when the renderer still has room for it.
        var sections = rows.Value.Select(row => new HandoffSection(
            row.Handoff.SessionId,
            row.Tool,
            redactor.Redact(row.Model),
            row.Handoff.UpdatedAt,
            Redact(row.Handoff.Task),
            Redact(row.Handoff.Done),
            Redact(row.Handoff.NextStep),
            Redact(row.Handoff.HalfDoneFiles),
            Redact(row.Handoff.RejectedApproaches)));
        return Result<string>.Success(HandoffText.Render(sections));
    }

    /// <inheritdoc />
    public async Task<Result> WriteAsync(CancellationToken cancellationToken)
    {
        var text = await RenderAsync(cancellationToken).ConfigureAwait(false);
        if (!text.IsSuccess)
        {
            return Result.Failure(text.Error);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var path = Path.Combine(repositoryRoot, ".tenet", "HANDOFF.md");
        return files.WriteText(repositoryRoot, path, text.Value, executable: false);
    }

    private Redacted<string>? Redact(string? value) => value is null ? null : redactor.Redact(value);

    // A list read from a planted database could hold a null; it is no data.
    private List<Redacted<string>> Redact(IReadOnlyList<string> values) =>
        [.. values.OfType<string>().Select(redactor.Redact)];
}

using Tenet.Core.Results;

namespace Tenet.Core.Handoff;

/// <summary>
/// Renders and writes <c>.tenet/HANDOFF.md</c> from the stored handoffs (SPEC.md §5.6, §7.10; FR-14): one section per
/// session whose handoff was updated in the last 7 days, newest first, every stored text redacted again and written on one
/// line. No LLM call and no git process.
/// </summary>
public interface IHandoffWriter
{
    /// <summary>The text of HANDOFF.md, rendered from the database; writes nothing (<c>tenet handoff</c>). Fails with DatabaseBusy.</summary>
    Task<Result<string>> RenderAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Renders as <see cref="RenderAsync"/> and replaces <c>.tenet/HANDOFF.md</c> as a whole file (SPEC.md §5.7): a temporary
    /// file in the same folder, then a move, links refused. Fails with DatabaseBusy or the file error; the old file is kept then.
    /// </summary>
    Task<Result> WriteAsync(CancellationToken cancellationToken);
}

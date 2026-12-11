using Tenet.Core.Results;

namespace Tenet.Core.Handoff;

/// <summary>
/// Renders the managed block of <c>AGENTS.md</c> from the approved rule files and writes it (SPEC.md §5.5, DECISIONS
/// P3-10): the rules that load in <c>warn</c> or <c>block</c> mode, ordinal by id, each summary redacted. Only the text
/// between the markers changes, and the file is written only when that text differs. A failure of the rules folder as a
/// whole, or an AGENTS.md that cannot be read or edited safely, is returned and nothing is written.
/// </summary>
public interface IAgentsBlockWriter
{
    /// <summary>
    /// Rewrites an existing block (after a rule is approved, edited or changes mode). With no AGENTS.md or no block it
    /// writes nothing and returns <see cref="AgentsBlockOutcome.NotInstalled"/>: only <c>tenet init</c> adds the block.
    /// </summary>
    Task<Result<AgentsBlockOutcome>> UpdateAsync(CancellationToken cancellationToken);

    /// <summary>As <see cref="UpdateAsync"/>, but creates AGENTS.md or appends the block when missing (<c>tenet init</c>).</summary>
    Task<Result<AgentsBlockOutcome>> InstallAsync(CancellationToken cancellationToken);
}

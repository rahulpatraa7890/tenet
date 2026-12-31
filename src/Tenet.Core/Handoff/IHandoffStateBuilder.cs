using Tenet.Core.Results;

namespace Tenet.Core.Handoff;

/// <summary>
/// Builds a session's handoff state from the database only, with no git process and no LLM call (SPEC.md §7.10;
/// DECISIONS P5-3). Called by the <c>post-tool-use</c> hook (T5.4).
/// </summary>
public interface IHandoffStateBuilder
{
    /// <summary>
    /// The task, done items, next step, half-done files and rejected approaches of session <paramref name="sessionId"/>,
    /// each redacted. A session with no stored data gives a state with no data. Fails with DatabaseBusy.
    /// </summary>
    Task<Result<HandoffState>> BuildAsync(string sessionId, CancellationToken cancellationToken);
}

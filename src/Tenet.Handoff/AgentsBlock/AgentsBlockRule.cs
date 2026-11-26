namespace Tenet.Handoff.AgentsBlock;

/// <summary>One rule line of the AGENTS.md block: <c>- [id] summary</c> (SPEC.md §5.5).</summary>
/// <param name="Id">The rule id.</param>
/// <param name="Summary">The rule's one-sentence summary.</param>
public sealed record AgentsBlockRule(string Id, string Summary);

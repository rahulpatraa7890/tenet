namespace Tenet.Core.Handoff;

/// <summary>
/// A stored handoff with its session's tool word (as the <c>sessions</c> table stores it, such as <c>claude-code</c>) and
/// stored model, for one section of HANDOFF.md (SPEC.md §5.6, §7.10; DECISIONS W4-f T5.4-5).
/// </summary>
public sealed record SessionHandoff(Domain.Handoff Handoff, string Tool, string Model);

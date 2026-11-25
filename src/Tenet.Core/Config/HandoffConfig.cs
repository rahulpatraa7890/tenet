namespace Tenet.Core.Config;

/// <summary>The <c>handoff</c> section of the repo config (SPEC.md §5.2).</summary>
/// <param name="Commit">False means <c>.tenet/HANDOFF.md</c> is git-ignored.</param>
public sealed record HandoffConfig(bool Commit);

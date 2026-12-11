namespace Tenet.Core.Handoff;

/// <summary>What <see cref="IAgentsBlockWriter"/> did to <c>AGENTS.md</c>.</summary>
public enum AgentsBlockOutcome
{
    /// <summary>The block was already current; nothing was written.</summary>
    Unchanged,

    /// <summary>The text between the markers was replaced.</summary>
    Updated,

    /// <summary>The block was appended to an AGENTS.md that had none (<c>tenet init</c> only).</summary>
    Added,

    /// <summary>AGENTS.md was created with the block (<c>tenet init</c> only).</summary>
    Created,

    /// <summary>There is no AGENTS.md or no block, and nothing was written: the developer should run <c>tenet init</c>.</summary>
    NotInstalled,
}

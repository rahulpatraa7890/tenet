namespace Tenet.Core.Domain;

/// <summary>How an AI edit was captured (ARCHITECTURE.md §5, <c>ai_edits.source</c>).</summary>
public enum AiEditSource
{
    /// <summary>Captured by a hook or <c>tenet sync</c> while the session ran.</summary>
    Live,

    /// <summary>Read by <c>tenet sync --history</c> from a transcript that already existed (SPEC.md §7.18).</summary>
    History,
}

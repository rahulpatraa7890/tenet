namespace Tenet.Core.Domain;

/// <summary>The kinds of normalised transcript events (ARCHITECTURE.md §5, <c>events.kind</c>).</summary>
public enum EventKind
{
    /// <summary>A message the user typed.</summary>
    UserMessage,

    /// <summary>A message the AI wrote.</summary>
    AiMessage,

    /// <summary>A tool call that is not an edit.</summary>
    ToolCall,

    /// <summary>A tool call that wrote to a file.</summary>
    Edit,
}

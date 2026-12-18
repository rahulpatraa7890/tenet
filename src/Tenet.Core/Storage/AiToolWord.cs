using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>The word the <c>sessions</c> table stores for an AI tool (ARCHITECTURE.md §5), for HANDOFF.md (SPEC.md §7.10).</summary>
public static class AiToolWord
{
    /// <summary>The stored word of <paramref name="tool"/>, such as <c>claude-code</c>.</summary>
    public static string Of(AiTool tool) => ColumnValues.AiTool.ToText(tool);
}

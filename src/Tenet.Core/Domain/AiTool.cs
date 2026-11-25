namespace Tenet.Core.Domain;

/// <summary>The AI tools v1 works with (REQUIREMENTS.md §3).</summary>
public enum AiTool
{
    /// <summary>Claude Code: capture and enforcement.</summary>
    ClaudeCode,

    /// <summary>Cursor: enforcement only in v1.</summary>
    Cursor,
}

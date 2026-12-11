using System.Text.Json;
using Tenet.Core.Capture;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// Reads a <c>tool_use</c> block. Claude Code's <c>Write</c> (<c>file_path</c>, <c>content</c>: the whole file) and
/// <c>Edit</c> (<c>file_path</c>, <c>old_string</c>, <c>new_string</c>, <c>replace_all</c>) tools are AI edits (FR-2);
/// a <c>replace_all</c> that is not a JSON <c>true</c> is read as false (DECISIONS P2-2c). Every other tool
/// is a tool call. File paths are kept as written; ingest makes them repo-relative (R-CODE-10).
/// </summary>
internal static class ClaudeCodeToolUse
{
    private const string WriteTool = "Write";
    private const string EditTool = "Edit";
    private const string FilePath = "file_path";

    /// <summary>The event of the block, or null when the block is malformed.</summary>
    public static TranscriptEvent? Map(JsonElement block, DateTimeOffset timestamp, string model)
    {
        if (ClaudeCodeLineMapper.StringProperty(block, "name") is not { } name
            || !JsonText.TryGetProperty(block, "input", out var input)
            || input.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return name switch
        {
            WriteTool => MapWrite(input, timestamp, model),
            EditTool => MapEdit(input, timestamp, model),
            _ => JsonText.RawTextOf(input) is { } inputJson ? new ToolCallEvent(timestamp, model, name, inputJson) : null,
        };
    }

    private static AiEditEvent? MapWrite(JsonElement input, DateTimeOffset timestamp, string model) =>
        ClaudeCodeLineMapper.StringProperty(input, FilePath) is { } file
        && ClaudeCodeLineMapper.StringProperty(input, "content") is { } content
            ? new AiEditEvent(timestamp, model, WriteTool, file, null, content)
            : null;

    private static AiEditEvent? MapEdit(JsonElement input, DateTimeOffset timestamp, string model) =>
        ClaudeCodeLineMapper.StringProperty(input, FilePath) is { } file
        && ClaudeCodeLineMapper.StringProperty(input, "old_string") is { } replaced
        && ClaudeCodeLineMapper.StringProperty(input, "new_string") is { } written
            ? new AiEditEvent(
                timestamp, model, EditTool, file, replaced, written, ClaudeCodeLineMapper.IsTrue(input, "replace_all"))
            : null;
}

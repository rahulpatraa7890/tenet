using System.Text.Json;
using Tenet.Core.Capture;
using Tenet.Core.Domain;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// Reads the <c>message</c> of a Claude Code <c>assistant</c> line: <c>text</c> blocks are AI messages,
/// <c>tool_use</c> blocks are tool calls or AI edits, and other blocks (such as <c>thinking</c>) are ignored. The
/// model is <c>message.model</c> (SPEC.md §7.9 step 3), or <see cref="ModelName.Unknown"/> when it is absent.
/// </summary>
internal static class ClaudeCodeAssistantMessage
{
    private const string TextBlock = "text";
    private const string ToolUseBlock = "tool_use";

    /// <summary>The events of the message, or null when the message is malformed.</summary>
    public static IReadOnlyList<TranscriptEvent>? Map(JsonElement message, DateTimeOffset timestamp)
    {
        if (ReadModel(message) is not { } model
            || !JsonText.TryGetProperty(message, "content", out var content)
            || content.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var events = new List<TranscriptEvent>();
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || !TryMapBlock(block, timestamp, model, events))
            {
                return null;
            }
        }

        return events;
    }

    /// <summary>The model, <see cref="ModelName.Unknown"/> when absent, or null when it is not a string.</summary>
    private static string? ReadModel(JsonElement message)
    {
        if (!JsonText.TryGetProperty(message, "model", out var model) || model.ValueKind == JsonValueKind.Null)
        {
            return ModelName.Unknown;
        }

        return model.ValueKind == JsonValueKind.String ? JsonText.StringOf(model) : null;
    }

    private static bool TryMapBlock(JsonElement block, DateTimeOffset timestamp, string model, List<TranscriptEvent> events)
    {
        switch (ClaudeCodeLineMapper.StringProperty(block, "type"))
        {
            case TextBlock:
                if (ClaudeCodeLineMapper.StringProperty(block, "text") is not { } text)
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(text))
                {
                    events.Add(new AiMessageEvent(timestamp, model, text));
                }

                return true;
            case ToolUseBlock:
                if (ClaudeCodeToolUse.Map(block, timestamp, model) is not { } toolEvent)
                {
                    return false;
                }

                events.Add(toolEvent);
                return true;
            default:
                return true;
        }
    }
}

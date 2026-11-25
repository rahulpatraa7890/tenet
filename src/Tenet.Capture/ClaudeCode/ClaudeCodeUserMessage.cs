using System.Text.Json;
using Tenet.Core.Capture;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// Reads the <c>message</c> of a Claude Code <c>user</c> line. Its <c>content</c> is the typed text, or an array of
/// blocks of which only <c>text</c> blocks were typed by the user. Tool results are recorded as <c>user</c> lines with
/// <c>tool_result</c> blocks; they are not user messages.
/// </summary>
internal static class ClaudeCodeUserMessage
{
    /// <summary>The events of the message, or null when the message is malformed.</summary>
    public static IReadOnlyList<TranscriptEvent>? Map(JsonElement message, DateTimeOffset timestamp)
    {
        if (!JsonText.TryGetProperty(message, "content", out var content))
        {
            return null;
        }

        var text = content.ValueKind switch
        {
            JsonValueKind.String => JsonText.StringOf(content),
            JsonValueKind.Array => TextOfBlocks(content),
            _ => null,
        };

        if (text is null)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(text) ? [] : [new UserMessageEvent(timestamp, text)];
    }

    /// <summary>The text blocks joined by new lines (empty when there are none), or null when a block is malformed.</summary>
    private static string? TextOfBlocks(JsonElement content)
    {
        var parts = new List<string>();
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (ClaudeCodeLineMapper.StringProperty(block, "type") != "text")
            {
                continue;
            }

            if (ClaudeCodeLineMapper.StringProperty(block, "text") is not { } part)
            {
                return null;
            }

            parts.Add(part);
        }

        return string.Join('\n', parts);
    }
}

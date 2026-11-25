using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Tenet.Core.Capture;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// Maps one line of a Claude Code transcript to zero or more events (SPEC.md §3.2, §7.1 step 5). Unknown fields and
/// content blocks are ignored; a line of an unknown type, or one whose needed fields are missing or of the wrong
/// type, is reported as skipped. Uses <see cref="JsonDocument"/>, so no reflection (R-AOT-3).
/// </summary>
internal static class ClaudeCodeLineMapper
{
    private const string UserLine = "user";
    private const string AssistantLine = "assistant";

    // Line types Claude Code 2.1.332 writes that carry nothing Tenet uses (fixture README, SPEC.md §3.2). They are
    // skipped quietly; any type not listed here or above is new and is skipped with a warning (FR-3).
    private static readonly FrozenSet<string> KnownUnusedLineTypes = FrozenSet.Create(
        StringComparer.Ordinal,
        "attachment",
        "system",
        "api-request",
        "api-request-blob",
        "api-request-shape",
        "session-owner",
        "derived-from",
        "queue-operation",
        "data-flow-records",
        "atis-latch",
        "last-prompt",
        "tools-used",
        "cost-state",
        "mode");

    public static MappedLine Map(ReadOnlyMemory<byte> line)
    {
        // JsonDocument accepts some strings it cannot turn into text later (invalid UTF-8, a lone surrogate escape);
        // reading one throws InvalidOperationException. Either failure makes only this line malformed (FR-3).
        try
        {
            return MapDocument(line);
        }
        catch (JsonException)
        {
            return MappedLine.Malformed;
        }
        catch (InvalidOperationException)
        {
            return MappedLine.Malformed;
        }
    }

    /// <summary>The string value of <paramref name="name"/>, or null when it is absent or not a string.</summary>
    internal static string? StringProperty(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static MappedLine MapDocument(ReadOnlyMemory<byte> line)
    {
        using (var document = JsonDocument.Parse(line))
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || StringProperty(root, "type") is not { } type)
            {
                return MappedLine.Malformed;
            }

            return type switch
            {
                UserLine => MapMessageLine(root, ClaudeCodeUserMessage.Map),
                AssistantLine => MapMessageLine(root, ClaudeCodeAssistantMessage.Map),
                _ when KnownUnusedLineTypes.Contains(type) => MappedLine.Nothing,
                _ => MappedLine.UnknownKind,
            };
        }
    }

    private static MappedLine MapMessageLine(
        JsonElement root,
        Func<JsonElement, DateTimeOffset, IReadOnlyList<TranscriptEvent>?> mapMessage)
    {
        if (!TryReadTimestamp(root, out var timestamp)
            || !root.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.Object
            || mapMessage(message, timestamp) is not { } events)
        {
            return MappedLine.Malformed;
        }

        return MappedLine.Of(events);
    }

    private static bool TryReadTimestamp(JsonElement root, out DateTimeOffset timestamp)
    {
        timestamp = default;
        return StringProperty(root, "timestamp") is { } text
            && DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out timestamp);
    }
}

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

    // The model Claude Code writes on notices it makes itself (API errors, login and limit messages), not a real model.
    private const string SyntheticModel = "<synthetic>";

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
        try
        {
            return MapDocument(line);
        }
        catch (JsonException)
        {
            return MappedLine.Malformed;
        }
    }

    /// <summary>The string value of <paramref name="name"/>, or null when it is absent, not a string, or cannot be decoded.</summary>
    internal static string? StringProperty(JsonElement element, string name) =>
        JsonText.TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String ? JsonText.StringOf(value) : null;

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
                UserLine => MapUserLine(root),
                AssistantLine => MapAssistantLine(root),
                _ when KnownUnusedLineTypes.Contains(type) => MappedLine.Nothing,
                _ => MappedLine.UnknownKind,
            };
        }
    }

    /// <summary>
    /// A user line is read first, so a malformed one still gives a warning (FR-3); its events are then dropped when the
    /// human did not type it.
    /// </summary>
    private static MappedLine MapUserLine(JsonElement root)
    {
        var mapped = MapMessageLine(root, ClaudeCodeUserMessage.Map);
        return mapped.SkipReason is null && IsNotTypedByTheUser(root) ? MappedLine.Nothing : mapped;
    }

    /// <summary>
    /// An assistant line's events, and the model it names (SPEC.md §7.9 step 3) unless it is a sub-agent
    /// (<c>isSidechain</c>) line, it names no model or <c>&lt;synthetic&gt;</c>, or it is malformed.
    /// </summary>
    private static MappedLine MapAssistantLine(JsonElement root)
    {
        var mapped = MapMessageLine(root, ClaudeCodeAssistantMessage.Map);
        if (mapped.SkipReason is not null
            || IsTrue(root, "isSidechain")
            || !JsonText.TryGetProperty(root, "message", out var message)
            || StringProperty(message, "model") is not { } model
            || string.IsNullOrWhiteSpace(model)
            || model == SyntheticModel)
        {
            return mapped;
        }

        return mapped with { MainThreadModel = model };
    }

    /// <summary>
    /// A user line the human did not type (SPEC.md §3.2, decision P10): a slash-command expansion or injected note
    /// (<c>isMeta</c>), or a sub-agent's prompt from its parent agent (<c>isSidechain</c>). Only a JSON <c>true</c>
    /// counts. Sub-agent assistant lines are read as usual, so their edits are AI edits.
    /// </summary>
    private static bool IsNotTypedByTheUser(JsonElement root) => IsTrue(root, "isMeta") || IsTrue(root, "isSidechain");

    /// <summary>True only when <paramref name="name"/> is a JSON <c>true</c>; absent, false or any other value is false.</summary>
    internal static bool IsTrue(JsonElement element, string name) =>
        JsonText.TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.True;

    private static MappedLine MapMessageLine(
        JsonElement root,
        Func<JsonElement, DateTimeOffset, IReadOnlyList<TranscriptEvent>?> mapMessage)
    {
        if (!TryReadTimestamp(root, out var timestamp)
            || !JsonText.TryGetProperty(root, "message", out var message)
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

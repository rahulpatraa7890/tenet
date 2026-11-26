using System.Text;
using System.Text.Json;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// The text of the project's <c>.claude/settings.json</c> and how Tenet's hook entries go into it (SPEC.md §3.1, §7.11):
/// which entries are there, and the file with the missing ones inserted. Init writes that result; uninstall checks its
/// own result against it (§7.15), so both use this one definition of what init adds.
/// </summary>
internal static class ClaudeCodeSettings
{
    /// <summary>The file, as the developer sees it.</summary>
    public const string Label = ".claude/settings.json";

    /// <summary>What a new file starts from: an empty object, so the hooks are inserted the same way as into an existing file.</summary>
    public const string EmptySettings = "{\n}\n";

    /// <summary>Whether a Claude Code hook config has one of Tenet's entries.</summary>
    public enum EntryState
    {
        /// <summary>No handler runs the entry's command.</summary>
        Missing,

        /// <summary>A handler is exactly what Tenet writes.</summary>
        Exact,

        /// <summary>A handler runs Tenet's command but differs in type, timeout, matcher or spacing.</summary>
        Different,
    }

    /// <summary>The outline of <paramref name="text"/>, or why Tenet does not edit it.</summary>
    public static Result<SettingsOutline> Parse(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        var bomLength = utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        var outline = JsonOutline.Parse(utf8, bomLength, Label);
        if (!outline.IsSuccess)
        {
            return Result<SettingsOutline>.Failure(outline.Error);
        }

        if (outline.Value is not JsonOutlineObject root)
        {
            return NotEditable("it is not a JSON object");
        }

        // JSON.parse keeps the last of two members with the same name, so an entry inserted into the first would never
        // run while init reported it added; such a file is ambiguous and left alone.
        var hooks = root.Find("hooks")?.Value;
        if ((root.DuplicateName() ?? hooks?.FirstDuplicateName()) is { } duplicate)
        {
            return NotEditable($"the name '{duplicate}' appears more than once in one object");
        }

        return hooks is null or JsonOutlineObject
            ? Result<SettingsOutline>.Success(new SettingsOutline(utf8, root, hooks as JsonOutlineObject))
            : NotEditable("its 'hooks' is not an object");
    }

    /// <summary>
    /// Exact: a group with exactly the entry's matcher holds a handler that is exactly what Tenet writes. Different: some
    /// handler runs Tenet's command (ignoring surrounding spaces) but differs in type, timeout, matcher or spacing, even
    /// when an exact one is there too, because Claude Code would run both.
    /// </summary>
    public static EntryState Find(JsonOutlineObject? hooks, ClaudeCodeHookEntry entry)
    {
        if (hooks?.Find(entry.Event)?.Value is not JsonOutlineArray groups)
        {
            return EntryState.Missing;
        }

        var sawExact = false;
        var sawDifferent = false;
        foreach (var group in groups.Items.OfType<JsonOutlineObject>())
        {
            if (group.Find("hooks")?.Value is not JsonOutlineArray handlers)
            {
                continue;
            }

            foreach (var handler in handlers.Items.OfType<JsonOutlineObject>())
            {
                if (handler.Find("command")?.Value is not JsonOutlineValue { Text: { } command } || command.Trim() != entry.Command)
                {
                    continue;
                }

                var exact = command == entry.Command
                    && handler.Find("type")?.Value is JsonOutlineValue { Text: "command" }
                    && handler.Find("timeout")?.Value is JsonOutlineValue { Literal: { } timeout }
                    && timeout == TimeoutText
                    && (group.Find("matcher")?.Value is JsonOutlineValue { Text: var matcher } ? matcher == entry.Matcher : entry.Matcher is null);
                sawExact |= exact;
                sawDifferent |= !exact;
            }
        }

        return sawDifferent ? EntryState.Different : sawExact ? EntryState.Exact : EntryState.Missing;
    }

    /// <summary>
    /// True when <paramref name="group"/> is exactly a group Tenet writes for <paramref name="entry"/>: its matcher (when
    /// the entry has one) and one handler with only the type, Tenet's command and Tenet's timeout. Layout is not compared.
    /// </summary>
    public static bool IsTenetGroup(JsonOutlineNode group, ClaudeCodeHookEntry entry) =>
        group is JsonOutlineObject { Members.Count: var count } groupObject
        && count == (entry.Matcher is null ? 1 : 2)
        && (entry.Matcher is null || groupObject.Find("matcher")?.Value is JsonOutlineValue { Text: var matcher } && matcher == entry.Matcher)
        && groupObject.Find("hooks")?.Value is JsonOutlineArray { Items: [JsonOutlineObject { Members.Count: 3 } handler] }
        && handler.Find("type")?.Value is JsonOutlineValue { Text: "command" }
        && handler.Find("command")?.Value is JsonOutlineValue { Text: var command } && command == entry.Command
        && handler.Find("timeout")?.Value is JsonOutlineValue { Literal: var timeout } && timeout == TimeoutText;

    /// <summary>
    /// The settings with <paramref name="missing"/> inserted, in the file's own layout: a new <c>hooks</c> object, new
    /// events at the end of it, or new groups at the end of an event's list. Insertions only (DECISIONS T1.15-h).
    /// </summary>
    public static Result<string> Insert(SettingsOutline settings, IReadOnlyList<ClaudeCodeHookEntry> missing)
    {
        var insertions = new JsonInsertions(settings.Utf8);
        if (settings.Hooks is not { } hooksObject)
        {
            insertions.AddMembers(settings.Root, [("hooks", writer => WriteEvents(writer, missing))]);
        }
        else
        {
            var newEvents = new List<(string Name, Action<Utf8JsonWriter> Value)>();
            foreach (var group in missing.GroupBy(entry => entry.Event))
            {
                switch (hooksObject.Find(group.Key)?.Value)
                {
                    case null:
                        newEvents.Add((group.Key, writer => WriteGroups(writer, group)));
                        break;
                    case JsonOutlineArray groups:
                        insertions.AddItems(groups, [.. group.Select(entry => (Action<Utf8JsonWriter>)(writer => WriteGroup(writer, entry)))]);
                        break;
                    default:
                        return Result<string>.Failure(NotEditableError($"its '{group.Key}' hooks are not a list"));
                }
            }

            if (newEvents.Count > 0)
            {
                insertions.AddMembers(hooksObject, newEvents);
            }
        }

        return Result<string>.Success(Encoding.UTF8.GetString(insertions.ApplyTo()));
    }

    private static string TimeoutText => HookCommand.TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Result<SettingsOutline> NotEditable(string reason) => Result<SettingsOutline>.Failure(NotEditableError(reason));

    private static Error NotEditableError(string reason) => new(ErrorCode.FileNotEditable, $"{Label} was not changed: {reason}.");

    private static void WriteEvents(Utf8JsonWriter writer, IEnumerable<ClaudeCodeHookEntry> missing)
    {
        writer.WriteStartObject();
        foreach (var group in missing.GroupBy(entry => entry.Event))
        {
            writer.WritePropertyName(group.Key);
            WriteGroups(writer, group);
        }

        writer.WriteEndObject();
    }

    private static void WriteGroups(Utf8JsonWriter writer, IEnumerable<ClaudeCodeHookEntry> group)
    {
        writer.WriteStartArray();
        foreach (var entry in group)
        {
            WriteGroup(writer, entry);
        }

        writer.WriteEndArray();
    }

    // {"matcher": "...", "hooks": [{"type": "command", "command": "tenet hook claude-code <event>", "timeout": 2}]}
    private static void WriteGroup(Utf8JsonWriter writer, ClaudeCodeHookEntry entry)
    {
        writer.WriteStartObject();
        if (entry.Matcher is { } matcher)
        {
            writer.WriteString("matcher", matcher);
        }

        writer.WritePropertyName("hooks");
        writer.WriteStartArray();
        writer.WriteStartObject();
        writer.WriteString("type", "command");
        writer.WriteString("command", entry.Command);
        writer.WriteNumber("timeout", HookCommand.TimeoutSeconds);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}

/// <summary>A parsed <c>.claude/settings.json</c>: its UTF-8 bytes, the root object and its <c>hooks</c> object (null when absent).</summary>
internal sealed record SettingsOutline(byte[] Utf8, JsonOutlineObject Root, JsonOutlineObject? Hooks);

using System.Text;
using System.Text.Json;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Merges Tenet's Claude Code hook entries into the project's <c>.claude/settings.json</c> (SPEC.md §3.1, §7.11).
/// Every entry is exactly <c>tenet hook claude-code &lt;event&gt;</c> with <c>"timeout": 2</c> (R-SEC-15); entries
/// already there are kept, and an event that already has exactly Tenet's entry is left alone, so a second run changes
/// nothing. An entry that runs Tenet's command but differs (timeout, type, matcher, spacing) is reported, never edited
/// or duplicated. The exact command string is the entry's Tenet marker, because JSON has no comments (R-SEC-15).
/// </summary>
internal sealed class ClaudeCodeHooksStep(GuardedFiles files, IReadOnlyList<ClaudeCodeHookEntry> entries) : IInitStep
{
    private const string Label = ".claude/settings.json";

    // What a new file starts from: an empty object, so the hooks are inserted the same way as into an existing file.
    private const string EmptySettings = "{\n}\n";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<InitMessage> messages =
            context.NoHooks ? [new InitMessage(InitOutcome.Note, "Claude Code hooks not written (--no-hooks).")]
            : !context.Config.Hooks.ClaudeCode ? [new InitMessage(InitOutcome.Note, "Claude Code hooks not written (hooks.claude_code is off).")]
            : Merge(context.RepositoryRoot);
        return Task.FromResult(messages);
    }

    private IReadOnlyList<InitMessage> Merge(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, ".claude", "settings.json");
        var read = files.ReadText(repositoryRoot, path);
        var folderExisted = Directory.Exists(Path.GetDirectoryName(path));
        if (!read.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, read.Error.Message)];
        }

        var utf8 = Encoding.UTF8.GetBytes(read.Value ?? EmptySettings);
        var bomLength = utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        var outline = JsonOutline.Parse(utf8, bomLength, Label);
        if (!outline.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, outline.Error.Message)];
        }

        if (outline.Value is not JsonOutlineObject root)
        {
            return [Refused("it is not a JSON object")];
        }

        // JSON.parse keeps the last of two members with the same name, so an entry inserted into the first would never
        // run while init reported it added; such a file is ambiguous and left alone.
        var hooks = root.Find("hooks")?.Value;
        if ((root.DuplicateName() ?? hooks?.FirstDuplicateName()) is { } duplicate)
        {
            return [Refused($"the name '{duplicate}' appears more than once in one object")];
        }

        if (hooks is not (null or JsonOutlineObject))
        {
            return [Refused("its 'hooks' is not an object")];
        }

        var messages = new List<InitMessage>();
        var missing = new List<ClaudeCodeHookEntry>();
        foreach (var entry in entries)
        {
            switch (Find(hooks as JsonOutlineObject, entry))
            {
                case EntryState.Exact:
                    break;
                case EntryState.Different:
                    messages.Add(new InitMessage(
                        InitOutcome.Refused,
                        $"{Label}: the {entry.Event} entry running `{entry.Command}` is not exactly what Tenet writes "
                        + $"(type \"command\", \"timeout\": {HookCommand.TimeoutSeconds}"
                        + (entry.Matcher is { } matcher ? $", matcher \"{matcher}\"" : ", no matcher")
                        + "), so Tenet did not change it. Fix it by hand, or remove it and run `tenet init` again."));
                    break;
                default:
                    missing.Add(entry);
                    break;
            }
        }

        if (missing.Count == 0)
        {
            return messages.Count == 0 ? [new InitMessage(InitOutcome.Unchanged, $"{Label} already has Tenet's Claude Code hooks.")] : messages;
        }

        var insertions = new JsonInsertions(utf8);
        if (hooks is not JsonOutlineObject hooksObject)
        {
            insertions.AddMembers(root, [("hooks", writer => WriteEvents(writer, missing))]);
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
                        return [.. messages, Refused($"its '{group.Key}' hooks are not a list")];
                }
            }

            if (newEvents.Count > 0)
            {
                insertions.AddMembers(hooksObject, newEvents);
            }
        }

        var written = files.WriteText(repositoryRoot, path, Encoding.UTF8.GetString(insertions.ApplyTo()), executable: false);
        messages.Add(written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, $"Added Claude Code hooks to {Label}: " + string.Join(", ", missing.Select(entry => entry.Command)) + ".")
            {
                Created = [.. read.Value is null ? [InstalledItem.ClaudeSettingsFile] : Array.Empty<InstalledItem>(), .. folderExisted ? Array.Empty<InstalledItem>() : [InstalledItem.ClaudeFolder]],
            }
            : new InitMessage(InitOutcome.Refused, written.Error.Message));
        return messages;
    }

    // Exact: a group with exactly the entry's matcher holds a handler that is exactly what Tenet writes. Different: some
    // handler runs Tenet's command (ignoring surrounding spaces) but differs in type, timeout, matcher or spacing, even
    // when an exact one is there too.
    private static EntryState Find(JsonOutlineObject? hooks, ClaudeCodeHookEntry entry)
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
                    && timeout == HookCommand.TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    && (group.Find("matcher")?.Value is JsonOutlineValue { Text: var matcher } ? matcher == entry.Matcher : entry.Matcher is null);
                sawExact |= exact;
                sawDifferent |= !exact;
            }
        }

        // A loose copy beside an exact entry is still reported: Claude Code would run both.
        return sawDifferent ? EntryState.Different : sawExact ? EntryState.Exact : EntryState.Missing;
    }

    private static InitMessage Refused(string reason) => new(InitOutcome.Refused, $"{Label} was not changed: {reason}.");

    private enum EntryState
    {
        Missing,
        Exact,
        Different,
    }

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

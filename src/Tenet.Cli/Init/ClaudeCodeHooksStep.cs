using System.Text;
using System.Text.Json;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Merges Tenet's Claude Code hook entries into the project's <c>.claude/settings.json</c> (SPEC.md §3.1, §7.11).
/// Every entry is exactly <c>tenet hook claude-code &lt;event&gt;</c> with <c>"timeout": 2</c> (R-SEC-15); entries
/// already there are kept, and an event that already runs Tenet's command is left alone, so a second run changes
/// nothing. The command string is the entry's Tenet marker, because JSON has no comments.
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
            : [Merge(context.RepositoryRoot)];
        return Task.FromResult(messages);
    }

    private InitMessage Merge(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, ".claude", "settings.json");
        var read = files.ReadText(repositoryRoot, path);
        if (!read.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        var utf8 = Encoding.UTF8.GetBytes(read.Value ?? EmptySettings);
        var bomLength = utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        var outline = JsonOutline.Parse(utf8, bomLength, Label);
        if (!outline.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, outline.Error.Message);
        }

        if (outline.Value is not JsonOutlineObject root)
        {
            return new InitMessage(InitOutcome.Refused, $"{Label} was not changed: it is not a JSON object.");
        }

        var hooks = root.Find("hooks")?.Value;
        if (hooks is not (null or JsonOutlineObject))
        {
            return new InitMessage(InitOutcome.Refused, $"{Label} was not changed: its 'hooks' is not an object.");
        }

        var missing = entries.Where(entry => !IsPresent(hooks as JsonOutlineObject, entry)).ToList();
        if (missing.Count == 0)
        {
            return new InitMessage(InitOutcome.Unchanged, $"{Label} already has Tenet's Claude Code hooks.");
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
                        return new InitMessage(InitOutcome.Refused, $"{Label} was not changed: its '{group.Key}' hooks are not a list.");
                }
            }

            if (newEvents.Count > 0)
            {
                insertions.AddMembers(hooksObject, newEvents);
            }
        }

        var written = files.WriteText(repositoryRoot, path, Encoding.UTF8.GetString(insertions.ApplyTo()), executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, $"Added Claude Code hooks to {Label}: " + string.Join(", ", missing.Select(entry => entry.Command)) + ".")
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }

    // An event runs Tenet's command when any of its groups has an entry with exactly that command.
    private static bool IsPresent(JsonOutlineObject? hooks, ClaudeCodeHookEntry entry) =>
        hooks?.Find(entry.Event)?.Value is JsonOutlineArray groups
        && groups.Items.OfType<JsonOutlineObject>().Any(group =>
            group.Find("hooks")?.Value is JsonOutlineArray handlers
            && handlers.Items.OfType<JsonOutlineObject>().Any(handler =>
                handler.Find("command")?.Value is JsonOutlineValue { Text: { } command } && command.Trim() == entry.Command));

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

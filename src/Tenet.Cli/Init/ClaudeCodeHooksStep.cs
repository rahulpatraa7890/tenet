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
    private const string Label = ClaudeCodeSettings.Label;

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
        var path = ClaudeCodeSettings.PathIn(repositoryRoot);
        var read = files.ReadText(repositoryRoot, path);
        var folderExisted = Directory.Exists(Path.GetDirectoryName(path));
        if (!read.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, read.Error.Message)];
        }

        // An ambiguous file (a name used twice) is left alone: an entry inserted into the ignored copy would never run.
        var settings = ClaudeCodeSettings.Parse(read.Value ?? EmptySettings);
        if (!settings.IsSuccess)
        {
            return [Refused(settings.Error.Message)];
        }

        var (utf8, root, hooks) = settings.Value;
        var messages = new List<InitMessage>();
        var missing = new List<ClaudeCodeHookEntry>();
        foreach (var entry in entries)
        {
            switch (ClaudeCodeSettings.Find(hooks, entry))
            {
                case ClaudeCodeEntryState.Exact:
                    break;
                case ClaudeCodeEntryState.Different:
                    messages.Add(new InitMessage(
                        InitOutcome.Refused,
                        $"{Label}: {ClaudeCodeSettings.Differs(entry)}, so Tenet did not change it. Fix it by hand, or remove it "
                        + "and run `tenet init` again."));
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
        if (hooks is not { } hooksObject)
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

    private static InitMessage Refused(string reason) => new(InitOutcome.Refused, $"{Label} was not changed: {reason}.");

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

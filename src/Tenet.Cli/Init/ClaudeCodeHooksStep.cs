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

        var settings = ClaudeCodeSettings.Parse(read.Value ?? ClaudeCodeSettings.EmptySettings);
        if (!settings.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, settings.Error.Message)];
        }

        var messages = new List<InitMessage>();
        var missing = new List<ClaudeCodeHookEntry>();
        foreach (var entry in entries)
        {
            switch (ClaudeCodeSettings.Find(settings.Value.Hooks, entry))
            {
                case ClaudeCodeSettings.EntryState.Exact:
                    break;
                case ClaudeCodeSettings.EntryState.Different:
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

        var merged = ClaudeCodeSettings.Insert(settings.Value, missing);
        if (!merged.IsSuccess)
        {
            return [.. messages, new InitMessage(InitOutcome.Refused, merged.Error.Message)];
        }

        var written = files.WriteText(repositoryRoot, path, merged.Value, executable: false);
        messages.Add(written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, $"Added Claude Code hooks to {Label}: " + string.Join(", ", missing.Select(entry => entry.Command)) + ".")
            {
                Created =
                [
                    .. read.Value is null ? [InstalledItem.ClaudeSettingsFile] : Array.Empty<InstalledItem>(),
                    .. folderExisted ? Array.Empty<InstalledItem>() : [InstalledItem.ClaudeFolder],
                    .. CreatedBlocks(settings.Value.Hooks, missing),
                ],
            }
            : new InitMessage(InitOutcome.Refused, written.Error.Message));
        return messages;
    }

    // The hooks object and event lists this insertion creates, for .tenet/installed.yml (T1.17-i): uninstall removes an
    // emptied one only when it is recorded, so an empty one the developer had comes back as it was.
    private static IEnumerable<InstalledItem> CreatedBlocks(JsonOutlineObject? hooks, IEnumerable<ClaudeCodeHookEntry> missing) =>
    [
        .. hooks is null ? [InstalledItem.ClaudeHooksObject] : Array.Empty<InstalledItem>(),
        .. missing.Where(entry => hooks?.Find(entry.Event) is null).Select(entry => entry.List).Distinct(),
    ];
}

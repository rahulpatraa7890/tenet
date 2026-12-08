using System.Text;
using Tenet.Cli.Init;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Takes Tenet's Claude Code hook entries out of <c>.claude/settings.json</c> (SPEC.md §7.15). Only a group that is
/// exactly what init writes is removed; another handler that runs a <c>tenet hook</c> command is reported and kept. An
/// event list or the <c>hooks</c> object left empty is removed only when <c>.tenet/installed.yml</c> says init created it
/// (T1.17-i), so a file nobody changed since init comes back byte for byte. The file and the <c>.claude</c> folder are
/// deleted only when <c>.tenet/installed.yml</c> lists them and nothing else is left. A listed item that is already gone
/// is reported as removed, so its flag is cleared (owner decision 2026-11-26).
/// </summary>
internal sealed class ClaudeCodeHooksRemovalStep(GuardedFiles files, GuardedDeletions deletions, IReadOnlyList<ClaudeCodeHookEntry> entries) : IUninstallStep
{
    private const string Label = ClaudeCodeSettings.Label;
    private const string TenetCommandStart = "tenet hook ";

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(context.RepositoryRoot, ".claude");
        var path = Path.Combine(folder, "settings.json");
        var messages = new List<InitMessage>();
        var read = files.ReadText(context.RepositoryRoot, path);
        if (!read.IsSuccess)
        {
            return Task.FromResult<IReadOnlyList<InitMessage>>([new InitMessage(InitOutcome.Refused, read.Error.Message)]);
        }

        // A recorded item that is already gone has its flag cleared too (owner decision 2026-11-26); a link was refused above.
        if (read.Value is null
            && Gone([InstalledItem.ClaudeSettingsFile, InstalledItem.ClaudeHooksObject, .. entries.Select(entry => entry.List)], context.Installed) is { } gone)
        {
            messages.Add(new InitMessage(InitOutcome.Note, $"{Label} is already gone, so there is nothing to remove from it.") { Removed = gone });
        }

        // Null when there is no file, or when it was refused: the refusal already says why it is kept.
        var left = read.Value is { } text ? Remove(context.RepositoryRoot, path, text, context.Installed, messages) : null;
        if (left == ClaudeCodeSettings.EmptySettings && context.Installed.Contains(InstalledItem.ClaudeSettingsFile))
        {
            var deleted = deletions.DeleteFile(context.RepositoryRoot, path);
            messages.Add(deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted {Label}, which tenet init created.") { Removed = [InstalledItem.ClaudeSettingsFile] }
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message));
        }
        else if (left is not null && context.Installed.Contains(InstalledItem.ClaudeSettingsFile))
        {
            messages.Add(new InitMessage(InitOutcome.Note, $"Kept {Label}: tenet init created it, but it has other content now."));
        }

        if (context.Installed.Contains(InstalledItem.ClaudeFolder) && Directory.Exists(folder) && !File.Exists(path))
        {
            var removed = deletions.DeleteEmptyFolder(context.RepositoryRoot, folder);
            messages.Add(!removed.IsSuccess ? new InitMessage(InitOutcome.Refused, removed.Error.Message)
                : removed.Value ? new InitMessage(InitOutcome.Changed, "Deleted the .claude folder, which tenet init created.") { Removed = [InstalledItem.ClaudeFolder] }
                : new InitMessage(InitOutcome.Note, "Kept the .claude folder: tenet init created it, but other files are in it now."));
        }
        else if (context.Installed.Contains(InstalledItem.ClaudeFolder) && IsGone(context.RepositoryRoot, folder))
        {
            messages.Add(new InitMessage(InitOutcome.Note, "The .claude folder, which tenet init created, is already gone.") { Removed = [InstalledItem.ClaudeFolder] });
        }

        return Task.FromResult<IReadOnlyList<InitMessage>>(messages);
    }

    // Nothing is at the path, not even a dangling link, and no folder on the way is a link.
    private static bool IsGone(string repositoryRoot, string path) =>
        GuardedFiles.Refuse(repositoryRoot, path) is null && !Directory.Exists(path) && !File.Exists(path);

    // The items of `candidates` that installed.yml records, or null when it records none of them.
    private static IReadOnlyList<InstalledItem>? Gone(IEnumerable<InstalledItem> candidates, IReadOnlySet<InstalledItem> installed) =>
        candidates.Where(installed.Contains).ToList() is { Count: > 0 } recorded ? recorded : null;

    // The recorded hooks object and event lists that the parsed file no longer holds.
    private IReadOnlyList<InstalledItem>? GoneBlocks(JsonOutlineObject? hooks, IReadOnlySet<InstalledItem> installed) =>
        hooks is null
            ? Gone([InstalledItem.ClaudeHooksObject, .. entries.Select(entry => entry.List)], installed)
            : Gone(entries.Where(entry => hooks.Find(entry.Event) is null).Select(entry => entry.List), installed);

    // "the `hooks` object, the `Stop` list" for the report.
    private string Describe(IEnumerable<InstalledItem> blocks) =>
        string.Join(", ", blocks.Select(block => block == InstalledItem.ClaudeHooksObject
            ? "the `hooks` object"
            : $"the `{entries.First(entry => entry.List == block).Event}` list"));

    // Removes Tenet's entries and returns the text left in the file, or null when it was left as it is because of a problem.
    private string? Remove(string repositoryRoot, string path, string text, IReadOnlySet<InstalledItem> installed, List<InitMessage> messages)
    {
        var settings = ClaudeCodeSettings.Parse(text);
        if (!settings.IsSuccess)
        {
            messages.Add(new InitMessage(InitOutcome.Refused, $"{Label} was not changed: {settings.Error.Message}."));
            return null;
        }

        if (GoneBlocks(settings.Value.Hooks, installed) is { } gone)
        {
            messages.Add(new InitMessage(InitOutcome.Note, $"{Label}: {Describe(gone)} that tenet init created {(gone.Count == 1 ? "is" : "are")} already gone.") { Removed = gone });
        }

        messages.AddRange(LooseEntries(settings.Value.Hooks).Select(command => new InitMessage(
            InitOutcome.Refused,
            $"{Label}: an entry running `{command}` is not exactly what Tenet writes, so Tenet kept it. Remove it yourself.")));

        // init writes one group per entry; more is not init's file, and is left as it is before any work grows with it.
        if (entries.FirstOrDefault(entry => Groups(settings.Value.Hooks, entry).Skip(1).Any()) is { } repeated)
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"{Label} has more Tenet entries than tenet init writes ({repeated.Event} runs `{repeated.Command}` more than once), "
                + "so Tenet did not change it. Remove the extra entries yourself."));
            return null;
        }

        // The outline skips comments, so a group can match what init writes and still hold the developer's comment (T1.17-c).
        if (entries.SelectMany(entry => Groups(settings.Value.Hooks, entry)).Any(group => JsonRemovals.HasComment(settings.Value.Utf8, group)))
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"{Label} has a comment inside one of Tenet's hook entries, so Tenet did not change the file. Remove the entries "
                + "running `tenet hook claude-code …` yourself."));
            return null;
        }

        if (Removed(settings.Value, installed) is not { } removal)
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"{Label}: a comment or other text is inside or next to what Tenet would remove (its entries, or a list or "
                + "hooks object init created), so Tenet did not change the file. Remove the entries running "
                + "`tenet hook claude-code …` yourself."));
            return null;
        }

        var (result, blocks) = removal;

        if (result == text)
        {
            messages.Add(new InitMessage(InitOutcome.Unchanged, $"{Label} has no hook entry Tenet wrote."));
            return text;
        }

        var written = files.WriteText(repositoryRoot, path, result, executable: false);
        messages.Add(!written.IsSuccess ? new InitMessage(InitOutcome.Refused, written.Error.Message)
            : GivesBack(result, settings.Value.Hooks, text) ? new InitMessage(InitOutcome.Changed, $"Removed Tenet's Claude Code hooks from {Label}.") { Removed = blocks }
            : new InitMessage(InitOutcome.Changed, $"Removed Tenet's Claude Code hooks from {Label}; the file changed after tenet init, so check its layout.") { Removed = blocks });
        return written.IsSuccess ? result : null;
    }

    // The text without Tenet's groups; an event list or the hooks object left empty goes too, but only when installed.yml
    // says init created it (T1.17-i), because an empty one the developer had looks byte for byte the same. Every range
    // comes from this one outline. With it, the blocks installed.yml records that go. Null when a node cannot be removed cleanly.
    private (string Text, IReadOnlyList<InstalledItem> Blocks)? Removed(ClaudeCodeSettingsOutline settings, IReadOnlySet<InstalledItem> installed)
    {
        if (settings.Hooks is not { } hooks)
        {
            return (Encoding.UTF8.GetString(settings.Utf8), []);
        }

        var ranges = new List<(int From, int To)>();
        var wholeEvents = new HashSet<int>();
        for (var index = 0; index < hooks.Members.Count; index++)
        {
            var member = hooks.Members[index];
            if (member.Value is not JsonOutlineArray groups || Entry(member.Name) is not { } entry)
            {
                continue;
            }

            var tenet = Enumerable.Range(0, groups.Items.Count).Where(item => ClaudeCodeSettings.IsTenetGroup(groups.Items[item], entry)).ToHashSet();
            if (tenet.Count == groups.Items.Count && installed.Contains(entry.List))
            {
                wholeEvents.Add(index);
            }
            else if (JsonRemovals.Items(settings.Utf8, groups, tenet) is { } items)
            {
                ranges.AddRange(items);
            }
            else
            {
                return null;
            }
        }

        if (wholeEvents.Count == hooks.Members.Count && installed.Contains(InstalledItem.ClaudeHooksObject))
        {
            var index = settings.Root.Members.ToList().FindIndex(member => member.Name == "hooks");
            return JsonRemovals.Members(settings.Utf8, settings.Root, new HashSet<int> { index }) is { } whole
                ? (Encoding.UTF8.GetString(JsonRemovals.Cut(settings.Utf8, whole)), [.. Lists(hooks, wholeEvents), InstalledItem.ClaudeHooksObject])
                : null;
        }

        if (JsonRemovals.Members(settings.Utf8, hooks, wholeEvents) is not { } members)
        {
            return null;
        }

        ranges.AddRange(members);
        return (Encoding.UTF8.GetString(JsonRemovals.Cut(settings.Utf8, ranges)), [.. Lists(hooks, wholeEvents)]);
    }

    // The installed.yml items of the event lists at `indices` of the hooks object.
    private IEnumerable<InstalledItem> Lists(JsonOutlineObject hooks, IEnumerable<int> indices) =>
        indices.Select(index => Entry(hooks.Members[index].Name)!.List);

    // True when init's own insertion on the result gives the current file back: nothing else changed since init.
    private bool GivesBack(string result, JsonOutlineObject? hooks, string text)
    {
        var found = entries.Where(entry => Groups(hooks, entry).Any()).ToList();
        return ClaudeCodeSettings.Parse(result) is { IsSuccess: true } parsed
               && ClaudeCodeSettings.Insert(parsed.Value, found) is { IsSuccess: true } again
               && again.Value == text;
    }

    private ClaudeCodeHookEntry? Entry(string hookEvent) => entries.FirstOrDefault(entry => entry.Event == hookEvent);

    private IEnumerable<JsonOutlineNode> Groups(JsonOutlineObject? hooks, ClaudeCodeHookEntry entry) =>
        hooks?.Find(entry.Event)?.Value is JsonOutlineArray groups ? groups.Items.Where(group => ClaudeCodeSettings.IsTenetGroup(group, entry)) : [];

    // Every handler that runs a `tenet hook` command outside a group exactly as init writes it.
    private IEnumerable<string> LooseEntries(JsonOutlineObject? hooks)
    {
        foreach (var member in hooks?.Members ?? [])
        {
            var entry = entries.FirstOrDefault(candidate => candidate.Event == member.Name);
            var groups = member.Value is JsonOutlineArray array ? array.Items : [];
            foreach (var group in groups.Where(group => entry is null || !ClaudeCodeSettings.IsTenetGroup(group, entry)))
            {
                var handlers = (group as JsonOutlineObject)?.Find("hooks")?.Value is JsonOutlineArray list ? list.Items : [];
                foreach (var handler in handlers)
                {
                    if ((handler as JsonOutlineObject)?.Find("command")?.Value is JsonOutlineValue { Text: { } command }
                        && command.Trim().StartsWith(TenetCommandStart, StringComparison.Ordinal))
                    {
                        yield return command.Trim();
                    }
                }
            }
        }
    }
}

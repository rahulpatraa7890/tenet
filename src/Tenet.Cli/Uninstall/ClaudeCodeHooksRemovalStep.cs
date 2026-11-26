using System.Text;
using Tenet.Cli.Init;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Takes Tenet's Claude Code hook entries out of <c>.claude/settings.json</c> (SPEC.md §7.15). Only a group that is
/// exactly what init writes is removed; another handler that runs a <c>tenet hook</c> command is reported and kept. The
/// result is checked by doing init's insertion on it again: when that gives the current file, the result is the file as
/// it was before init, byte for byte, including the <c>hooks</c> object or event lists init created. When it does not
/// (the file changed since), only Tenet's groups are removed. The file and the <c>.claude</c> folder are deleted only when
/// <c>.tenet/installed.yml</c> lists them and nothing else is left.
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

        if (read.Value is { } text && Remove(context.RepositoryRoot, path, text, messages) is { } left
            && left == ClaudeCodeSettings.EmptySettings && context.Installed.Contains(InstalledItem.ClaudeSettingsFile))
        {
            var deleted = deletions.DeleteFile(context.RepositoryRoot, path);
            messages.Add(deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted {Label}, which tenet init created.")
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message));
        }
        else if (read.Value is not null && context.Installed.Contains(InstalledItem.ClaudeSettingsFile))
        {
            messages.Add(new InitMessage(InitOutcome.Note, $"Kept {Label}: tenet init created it, but it has other content now."));
        }

        if (context.Installed.Contains(InstalledItem.ClaudeFolder) && Directory.Exists(folder) && !File.Exists(path))
        {
            var removed = deletions.DeleteEmptyFolder(context.RepositoryRoot, folder);
            messages.Add(!removed.IsSuccess ? new InitMessage(InitOutcome.Refused, removed.Error.Message)
                : removed.Value ? new InitMessage(InitOutcome.Changed, "Deleted the .claude folder, which tenet init created.")
                : new InitMessage(InitOutcome.Note, "Kept the .claude folder: tenet init created it, but other files are in it now."));
        }

        return Task.FromResult<IReadOnlyList<InitMessage>>(messages);
    }

    // Removes Tenet's entries and returns the text left in the file, or null when it was left as it is because of a problem.
    private string? Remove(string repositoryRoot, string path, string text, List<InitMessage> messages)
    {
        var settings = ClaudeCodeSettings.Parse(text);
        if (!settings.IsSuccess)
        {
            messages.Add(new InitMessage(InitOutcome.Refused, settings.Error.Message));
            return null;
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

        var found = entries.Where(entry => Groups(settings.Value.Hooks, entry).Any()).ToList();
        if (found.Count == 0)
        {
            messages.Add(new InitMessage(InitOutcome.Unchanged, $"{Label} has no hook entry Tenet wrote."));
            return text;
        }

        // Of the plans that give init's file back, the one that removes most is used: an event list or hooks object init
        // created looks byte for byte like an empty one init added to, and the created one is far more common (a fresh
        // repository, settings without hooks). SPEC.md §7.15 says the least; that conflicts with FR-20 and waits for the owner
        // (T1.17 re-review). When no plan gives the file back (it changed since init), the one that removes most as well.
        var candidates = Plans(settings.Value).Select(plan => Apply(settings.Value, plan)).OfType<string>().ToList();
        var exact = candidates.LastOrDefault(candidate =>
            ClaudeCodeSettings.Parse(candidate) is { IsSuccess: true } parsed
            && ClaudeCodeSettings.Insert(parsed.Value, found) is { IsSuccess: true } again
            && again.Value == text);
        var result = exact ?? candidates.LastOrDefault();
        if (result is null)
        {
            messages.Add(new InitMessage(
                InitOutcome.Refused,
                $"{Label}: Tenet's hook entries are not separated from their neighbours by a plain comma (a comment, say), so Tenet "
                + "did not change the file. Remove the entries running `tenet hook claude-code …` yourself."));
            return null;
        }

        var written = files.WriteText(repositoryRoot, path, result, executable: false);
        messages.Add(!written.IsSuccess ? new InitMessage(InitOutcome.Refused, written.Error.Message)
            : exact is not null ? new InitMessage(InitOutcome.Changed, $"Removed Tenet's Claude Code hooks from {Label}.")
            : new InitMessage(InitOutcome.Changed, $"Removed Tenet's Claude Code hooks from {Label}; the file changed after tenet init, so check its layout."));
        return written.IsSuccess ? result : null;
    }

    // From least to most removed: Tenet's groups alone; then also each set of event lists that hold nothing but Tenet's
    // groups, smallest first; last, the whole hooks object when it holds nothing but such lists.
    private IEnumerable<Plan> Plans(SettingsOutline settings)
    {
        var events = settings.Hooks?.Members
            .Where(member => member.Value is JsonOutlineArray { Items.Count: > 0 } groups
                             && Entry(member.Name) is { } entry
                             && groups.Items.All(group => ClaudeCodeSettings.IsTenetGroup(group, entry)))
            .Select(member => member.Name)
            .ToList() ?? [];
        foreach (var mask in Enumerable.Range(0, 1 << events.Count).OrderBy(mask => int.PopCount(mask)))
        {
            yield return new Plan(WholeHooks: false, WholeEvents: [.. events.Where((_, index) => (mask & (1 << index)) != 0)]);
        }

        if (settings.Hooks is { Members.Count: > 0 } hooks && events.Count == hooks.Members.Count)
        {
            yield return new Plan(WholeHooks: true, WholeEvents: []);
        }
    }

    // The text with the plan applied, every range taken from this one outline; null when a node cannot be removed cleanly.
    private string? Apply(SettingsOutline settings, Plan plan)
    {
        if (settings.Hooks is not { } hooks)
        {
            return null;
        }

        var ranges = new List<(int From, int To)>();
        if (plan.WholeHooks)
        {
            var index = settings.Root.Members.ToList().FindIndex(member => member.Name == "hooks");
            return JsonRemovals.Members(settings.Utf8, settings.Root, new HashSet<int> { index }) is { } whole
                ? Encoding.UTF8.GetString(JsonRemovals.Cut(settings.Utf8, whole))
                : null;
        }

        var wholeEvents = new HashSet<int>();
        for (var index = 0; index < hooks.Members.Count; index++)
        {
            var member = hooks.Members[index];
            if (plan.WholeEvents.Contains(member.Name))
            {
                wholeEvents.Add(index);
            }
            else if (member.Value is JsonOutlineArray groups && Entry(member.Name) is { } entry)
            {
                var tenet = Enumerable.Range(0, groups.Items.Count).Where(item => ClaudeCodeSettings.IsTenetGroup(groups.Items[item], entry)).ToHashSet();
                if (JsonRemovals.Items(settings.Utf8, groups, tenet) is not { } items)
                {
                    return null;
                }

                ranges.AddRange(items);
            }
        }

        if (JsonRemovals.Members(settings.Utf8, hooks, wholeEvents) is not { } members)
        {
            return null;
        }

        ranges.AddRange(members);
        return Encoding.UTF8.GetString(JsonRemovals.Cut(settings.Utf8, ranges));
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

    private sealed record Plan(bool WholeHooks, IReadOnlyList<string> WholeEvents);
}

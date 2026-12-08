using Tenet.Core.Doctor;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// lefthook (SPEC.md §7.11): its config file lists the commands of each git hook, and the scripts it installs in the
/// hooks folder run them. Tenet adds a <c>tenet</c> command to <c>pre-commit</c> and <c>post-commit</c> in the YAML
/// config, keeping every other line as it is.
/// </summary>
internal sealed class LefthookSetup(GuardedFiles files, YamlHookConfigCheck check) : IGitHookSetup
{
    private const string CommandName = "tenet";
    private const int DefaultIndent = 2;

    private static readonly string[] YamlNames = ["lefthook.yml", "lefthook.yaml", ".lefthook.yml", ".lefthook.yaml"];
    private static readonly string[] OtherNames = ["lefthook.json", "lefthook.toml", ".lefthook.json", ".lefthook.toml", "lefthook.jsonc", ".lefthook.jsonc"];

    // Every hook Tenet may add to; a marked line for any of them is one Tenet writes.
    private static readonly string[] TenetHooks = [GitHooksStep.PreCommit, GitHooksStep.PostCommit];

    /// <inheritdoc />
    public bool Applies(GitHookSite site) => YamlNames.Concat(OtherNames).Any(name => File.Exists(Path.Combine(site.RepositoryRoot, name)));

    /// <inheritdoc />
    public DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        if (YamlNames.FirstOrDefault(candidate => File.Exists(Path.Combine(site.RepositoryRoot, candidate))) is not { } name)
        {
            return DiagnosticResult.Warn(
                "Your lefthook config is not YAML, so Tenet does not check it.",
                "Make sure it runs " + string.Join(" and ", hookNames.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` ({hook})")) + ".");
        }

        return check.Inspect(
            site, name, hookNames, hook => "run: " + HookCommand.For(HookToolName.Git, hook), TenetHooks.SelectMany(NewHook), _ => "lefthook install");
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var name = YamlNames.FirstOrDefault(candidate => File.Exists(Path.Combine(site.RepositoryRoot, candidate)));
        if (name is null)
        {
            return [Refused("Your lefthook config is not YAML, so Tenet did not change it", hookNames)];
        }

        var path = Path.Combine(site.RepositoryRoot, name);
        var read = files.ReadText(site.RepositoryRoot, path);
        if (!read.IsSuccess || read.Value is not { } text)
        {
            return [new InitMessage(InitOutcome.Refused, read.IsSuccess ? $"{name} cannot be read." : read.Error.Message)];
        }

        var messages = new List<InitMessage>();
        var missing = new List<string>();
        foreach (var hook in hookNames)
        {
            if (MarkedLines.HasMarkedLine(text, "run: " + HookCommand.For(HookToolName.Git, hook)))
            {
                messages.Add(new InitMessage(InitOutcome.Unchanged, $"{name} already runs `{HookCommand.For(HookToolName.Git, hook)}`."));
            }
            else
            {
                missing.Add(hook);
            }
        }

        if (missing.Count == 0)
        {
            return messages;
        }

        var outline = YamlOutline.Parse(text, name);
        if (!outline.IsSuccess)
        {
            return [.. messages, Refused(outline.Error.Message, missing)];
        }

        if (outline.Value is not (null or YamlOutlineMapping { IsBlock: true }))
        {
            return [.. messages, Refused($"{name} is not a YAML mapping, so Tenet did not change it", missing)];
        }

        var root = outline.Value as YamlOutlineMapping;
        var insertions = new YamlInsertions();
        var newHooks = new List<string>();
        foreach (var hook in missing)
        {
            if (root?.Find(hook) is not { } entry)
            {
                newHooks.Add(hook);
                continue;
            }

            if (Plan(text, entry, hook, insertions) is { } problem)
            {
                return [.. messages, Refused($"{name}: {problem}, so Tenet did not change it", missing)];
            }
        }

        // A merge key at the top could already bring in the hook Tenet would add, which a new key would then replace.
        if (newHooks.Count > 0 && root is { SharesContent: true })
        {
            return [.. messages, Refused($"{name}: its top level uses a YAML merge key, anchor or alias, so Tenet did not change it", missing)];
        }

        // New hooks go at the end of the file, after any line added inside an existing hook at the same place.
        insertions.Add(text.Length, newHooks.SelectMany(NewHook));
        var written = files.WriteText(site.RepositoryRoot, path, insertions.ApplyTo(text), executable: false);
        if (!written.IsSuccess)
        {
            return [.. messages, new InitMessage(InitOutcome.Refused, written.Error.Message)];
        }

        messages.AddRange(missing.Select(hook =>
            new InitMessage(InitOutcome.Changed, $"Added a `{CommandName}` command that runs `{HookCommand.For(HookToolName.Git, hook)}` to {name}.")));
        messages.AddRange(newHooks.Select(hook =>
            new InitMessage(InitOutcome.Note, $"Run `lefthook install` so git runs the new {hook} hook of {name}.")));
        return messages;
    }

    // Adds the command inside an existing hook entry; returns a problem when its shape is not one Tenet edits.
    private static string? Plan(string text, YamlOutlineEntry hookEntry, string hook, YamlInsertions insertions)
    {
        if (hookEntry.Value is not YamlOutlineMapping { IsBlock: true, Entries.Count: > 0 } hookMapping)
        {
            return $"'{hook}' is not a block mapping";
        }

        // Adding to a mapping shared through an anchor, or one that merges another (`<<: *base`), would change other
        // hooks or hide the commands the merge brings in.
        if (hookMapping.SharesContent)
        {
            return $"'{hook}' uses a YAML merge key, anchor or alias";
        }

        var command = HookCommand.For(HookToolName.Git, hook);
        if (hookMapping.Find("commands") is not { } commands)
        {
            var indent = TextLines.ColumnOf(text, hookMapping.Entries[0].Key.Start);
            var step = Step(indent - TextLines.ColumnOf(text, hookEntry.Key.Start));
            insertions.Add(TextLines.NextLineStart(text, hookMapping.ContentEnd),
            [
                TextLines.Spaces(indent) + "commands:",
                TextLines.Spaces(indent + step) + CommandName + ":",
                TextLines.Spaces(indent + (2 * step)) + "run: " + command,
            ]);
            return null;
        }

        if (commands.Value is not YamlOutlineMapping { IsBlock: true, Entries.Count: > 0 } commandMapping)
        {
            return $"'{hook}.commands' is not a block mapping";
        }

        if (commandMapping.SharesContent)
        {
            return $"'{hook}.commands' uses a YAML merge key, anchor or alias";
        }

        if (commandMapping.Find(CommandName) is not null)
        {
            return $"'{hook}.commands' already has a command named '{CommandName}'";
        }

        var commandIndent = TextLines.ColumnOf(text, commandMapping.Entries[0].Key.Start);
        var commandStep = Step(commandIndent - TextLines.ColumnOf(text, commands.Key.Start));
        insertions.Add(TextLines.NextLineStart(text, commandMapping.ContentEnd),
        [
            TextLines.Spaces(commandIndent) + CommandName + ":",
            TextLines.Spaces(commandIndent + commandStep) + "run: " + command,
        ]);
        return null;
    }

    private static IEnumerable<string> NewHook(string hook) =>
    [
        hook + ":",
        TextLines.Spaces(DefaultIndent) + "commands:",
        TextLines.Spaces(2 * DefaultIndent) + CommandName + ":",
        TextLines.Spaces(3 * DefaultIndent) + "run: " + HookCommand.For(HookToolName.Git, hook),
    ];

    private static int Step(int step) => step > 0 ? step : DefaultIndent;

    private static InitMessage Refused(string reason, IEnumerable<string> hooks) =>
        new(InitOutcome.Refused,
            $"{reason.TrimEnd('.')}. Add a lefthook command that runs "
            + string.Join(" and ", hooks.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` ({hook})")) + " yourself.");
}

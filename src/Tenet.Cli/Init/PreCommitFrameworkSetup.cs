using Tenet.Core.Doctor;
using Tenet.Core.Hooks;
using Tenet.Core.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// The pre-commit framework (SPEC.md §7.11): <c>.pre-commit-config.yaml</c> lists hook repositories, and the script it
/// installs runs them. Tenet adds one <c>repo: local</c> entry with a <c>system</c> hook per git hook, keeping every
/// other line as it is; <c>uninstall</c> takes those lines out again (§7.15).
/// </summary>
internal sealed class PreCommitFrameworkSetup(GuardedFiles files, YamlHookConfigCheck check) : IGitHookSetup
{
    private const string FileName = ".pre-commit-config.yaml";
    private const int DefaultIndent = 2;

    // Every line Tenet may write: the `repos:` key and a local repository with a hook for each git hook it handles.
    private static readonly string[] TenetLines =
        ["repos:", .. LocalRepository(0, DefaultIndent, [GitHooksStep.PreCommit, GitHooksStep.PostCommit])];

    /// <inheritdoc />
    public bool Applies(GitHookSite site) => File.Exists(Path.Combine(site.RepositoryRoot, FileName));

    /// <inheritdoc />
    public DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames) =>
        check.Inspect(
            site, FileName, hookNames, hook => "entry: " + HookCommand.For(HookToolName.Git, hook), TenetLines,
            hook => "pre-commit install --hook-type " + hook);

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var path = Path.Combine(site.RepositoryRoot, FileName);
        var read = files.ReadText(site.RepositoryRoot, path);
        if (!read.IsSuccess || read.Value is not { } text)
        {
            return [new InitMessage(InitOutcome.Refused, read.IsSuccess ? $"{FileName} cannot be read." : read.Error.Message)];
        }

        var messages = new List<InitMessage>();
        var missing = new List<string>();
        foreach (var hook in hookNames)
        {
            if (MarkedLines.HasMarkedLine(text, "entry: " + HookCommand.For(HookToolName.Git, hook)))
            {
                messages.Add(new InitMessage(InitOutcome.Unchanged, $"{FileName} already runs `{HookCommand.For(HookToolName.Git, hook)}`."));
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

        var added = AddHooks(text, missing);
        if (!added.IsSuccess)
        {
            return [.. messages, Refused(added.Error.Message, missing)];
        }

        var written = files.WriteText(site.RepositoryRoot, path, added.Value, executable: false);
        if (!written.IsSuccess)
        {
            return [.. messages, new InitMessage(InitOutcome.Refused, written.Error.Message)];
        }

        messages.AddRange(missing.Select(hook =>
            new InitMessage(InitOutcome.Changed, $"Added a local hook that runs `{HookCommand.For(HookToolName.Git, hook)}` to {FileName}.")));
        messages.Add(new InitMessage(
            InitOutcome.Note,
            "Run `pre-commit install " + string.Join(' ', missing.Select(hook => "--hook-type " + hook)) + "` so git runs them."));
        return messages;
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Remove(GitHookSite site, IReadOnlyList<string> hookNames, IReadOnlySet<InstalledItem> installed) =>
        MarkedYamlRemoval.Remove(
            files, site.RepositoryRoot, Path.Combine(site.RepositoryRoot, FileName), FileName, hookNames,
            (text, hooks) => AddHooks(text, hooks) is { IsSuccess: true } added ? added.Value : null);

    // The config with one `repo: local` entry running `hooks` added, or why Tenet does not edit it. Lines are only added.
    private static Result<string> AddHooks(string text, IReadOnlyList<string> hooks)
    {
        var outline = YamlOutline.Parse(text, FileName);
        if (!outline.IsSuccess)
        {
            return Result<string>.Failure(outline.Error);
        }

        var insertions = new YamlInsertions();
        // A merge key, anchor or alias could share the list or bring in another one, so a new entry might change other
        // nodes or be hidden; such a file is reported, not edited.
        switch (outline.Value)
        {
            case YamlOutlineMapping { SharesContent: true }:
            case YamlOutlineMapping root when root.Find("repos")?.Value is YamlOutlineSequence { SharesContent: true }:
                return Problem($"{FileName} uses a YAML merge key, anchor or alias, so Tenet did not change it");
            case null:
            case YamlOutlineMapping { IsBlock: true } root when root.Find("repos") is null:
                insertions.Add(text.Length, ["repos:", .. LocalRepository(0, DefaultIndent, hooks)]);
                break;
            case YamlOutlineMapping { IsBlock: true } root
                when root.Find("repos")!.Value is YamlOutlineSequence { IsBlock: true, Items.Count: > 0 } repos
                     && TextLines.LinePrefix(text, repos.Items[0].Start) is var prefix && prefix.Trim() == "-":
                insertions.Add(
                    TextLines.NextLineStart(text, repos.ContentEnd),
                    LocalRepository(prefix.IndexOf('-', StringComparison.Ordinal), prefix.Length, hooks));
                break;
            default:
                return Problem($"{FileName} has no 'repos' list Tenet can add to, so Tenet did not change it");
        }

        return Result<string>.Success(insertions.ApplyTo(text));
    }

    // One `repo: local` entry; its dash at column `dash`, its keys at column `keys`.
    private static IEnumerable<string> LocalRepository(int dash, int keys, IEnumerable<string> hooks)
    {
        yield return TextLines.Spaces(dash) + "-" + TextLines.Spaces(keys - dash - 1) + "repo: local";
        yield return TextLines.Spaces(keys) + "hooks:";
        var item = TextLines.Spaces(keys + DefaultIndent);
        foreach (var hook in hooks)
        {
            yield return TextLines.Spaces(keys) + "- id: tenet-" + hook;
            yield return item + "name: tenet " + hook;
            yield return item + "entry: " + HookCommand.For(HookToolName.Git, hook);
            yield return item + "language: system";
            yield return item + "pass_filenames: false";
            yield return item + "always_run: true";
            yield return item + "stages: [" + hook + "]";
        }
    }

    private static Result<string> Problem(string reason) => Result<string>.Failure(new Error(ErrorCode.FileNotEditable, reason));

    private static InitMessage Refused(string reason, IEnumerable<string> hooks) =>
        new(InitOutcome.Refused,
            $"{reason.TrimEnd('.')}. Add a local hook that runs "
            + string.Join(" and ", hooks.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` at stage {hook}")) + " yourself.");
}

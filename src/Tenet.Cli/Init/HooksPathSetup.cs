using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// A <c>core.hooksPath</c> that no other hook manager owns (SPEC.md §7.11). Tenet adds its line to the scripts there,
/// but only when the folder is inside the repository: a hooks path elsewhere (a folder shared by all of the user's
/// repositories, or one a repository's config points anywhere) is outside what Tenet may write (R-SEC-6). That folder is
/// git's hooks folder, so a script init creates there is recorded as the git pre-commit or post-commit script.
/// </summary>
internal sealed class HooksPathSetup(HookScripts scripts) : IGitHookSetup
{
    /// <inheritdoc />
    public bool Applies(GitHookSite site) => site.Location.ConfiguredPath is not null;

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        if (RelativeFolder(site) is not { } relative)
        {
            return
            [
                new InitMessage(
                    InitOutcome.Refused,
                    $"git runs hooks from {site.Location.Directory} (core.hooksPath), which is outside this repository, so Tenet did not "
                    + "change it. Add these lines to the hooks there yourself: "
                    + string.Join(", ", hookNames.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` in {hook}")) + "."),
            ];
        }

        return [.. hookNames.Select(hook => scripts.Add(
            site.RepositoryRoot, ScriptPath(site, hook), Display(relative, hook), hook, afterHuskyLoader: false, Item(hook)))];
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Remove(GitHookSite site, IReadOnlyList<string> hookNames, IReadOnlySet<InstalledItem> installed)
    {
        if (RelativeFolder(site) is not { } relative)
        {
            return
            [
                new InitMessage(
                    InitOutcome.Note,
                    $"git runs hooks from {site.Location.Directory} (core.hooksPath), which is outside this repository; Tenet "
                    + "never writes there, so it did not change it. If you added Tenet's lines there yourself, remove them."),
            ];
        }

        return [.. hookNames.SelectMany(hook => scripts.Remove(
            site.RepositoryRoot, ScriptPath(site, hook), Display(relative, hook), hook, Item(hook), installed))];
    }

    // The hooks folder relative to the repository root, or null when it is the root itself or outside it.
    private static string? RelativeFolder(GitHookSite site)
    {
        var relative = Path.GetRelativePath(site.RepositoryRoot, site.Location.Directory);
        return relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathFullyQualified(relative)
            ? null
            : relative;
    }

    private static string ScriptPath(GitHookSite site, string hook) => Path.Combine(site.Location.Directory, hook);

    private static string Display(string relative, string hook) => Path.Combine(relative, hook).Replace(Path.DirectorySeparatorChar, '/');

    private static InstalledItem Item(string hook) => hook == GitHooksStep.PreCommit ? InstalledItem.GitPreCommit : InstalledItem.GitPostCommit;
}

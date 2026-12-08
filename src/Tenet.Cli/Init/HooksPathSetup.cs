using Tenet.Core.Doctor;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// A <c>core.hooksPath</c> that no other hook manager owns (SPEC.md §7.11). Tenet adds its line to the scripts there,
/// but only when the folder is inside the repository: a hooks path elsewhere (a folder shared by all of the user's
/// repositories, or one a repository's config points anywhere) is outside what Tenet may write (R-SEC-6). A script there
/// may be committed and shared, so no <c>installed.yml</c> flag names it: uninstall takes Tenet's line out and never
/// deletes the file (§7.15).
/// </summary>
internal sealed class HooksPathSetup(HookScripts scripts) : IGitHookSetup
{
    private static readonly string[] HuskyFolders = [".husky", Path.Combine(".husky", "_")];

    /// <inheritdoc />
    public bool Applies(GitHookSite site) => site.Location.ConfiguredPath is not null;

    /// <inheritdoc />
    public DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var folder = site.Location.Directory;
        if (RelativeFolder(site) is not { } relative)
        {
            return DiagnosticResult.Warn(
                $"git runs hooks from {folder} (core.hooksPath), which is outside this repository, so Tenet does not check them.",
                "Make sure they run " + string.Join(" and ", hookNames.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` ({hook})")) + ".");
        }

        return DiagnosticResult.Combine([.. hookNames.Select(hook => scripts.Inspect(
            site.RepositoryRoot, ScriptPath(site, hook), Display(relative, hook), hook, afterHuskyLoader: false))]);
    }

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
            site.RepositoryRoot, ScriptPath(site, hook), Display(relative, hook), hook, afterHuskyLoader: false, createdItem: null))];
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Remove(GitHookSite site, IReadOnlyList<string> hookNames, IReadOnlySet<InstalledItem> installed)
    {
        if (site.Location.ConfiguredPath is null || IsOtherSetupsFolder(site))
        {
            return [];
        }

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

        var messages = new List<InitMessage>();
        foreach (var hook in hookNames)
        {
            var removed = scripts.Remove(site.RepositoryRoot, ScriptPath(site, hook), Display(relative, hook), hook, createdItem: null, installed);
            messages.AddRange(removed);
            if (removed.Any(message => message.Outcome == InitOutcome.Changed))
            {
                messages.Add(new InitMessage(
                    InitOutcome.Note,
                    $"Kept {Display(relative, hook)}: Tenet never deletes a file in a core.hooksPath folder; delete it yourself if you do not need it."));
            }
        }

        return messages;
    }

    // husky's folders and the git directory's own hooks folder are cleaned by their own setups, with their own flags.
    private static bool IsOtherSetupsFolder(GitHookSite site)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(site.Location.Directory));
        return string.Equals(folder, Path.TrimEndingDirectorySeparator(site.Location.GitDirectoryHooks), comparison)
               || HuskyFolders.Any(husky => string.Equals(folder, Path.Combine(site.RepositoryRoot, husky), comparison));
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
}

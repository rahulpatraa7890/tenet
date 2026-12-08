using Tenet.Core.Doctor;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// No hook manager: git runs the scripts in the hooks folder of the git directory (<c>.git/hooks</c>; for a linked
/// worktree, the main repository's). Tenet creates or appends to <c>pre-commit</c> and <c>post-commit</c> there
/// (SPEC.md §7.11). It applies to every repository, so it is the last setup tried.
/// </summary>
internal sealed class GitHooksFolderSetup(HookScripts scripts) : IGitHookSetup
{
    /// <inheritdoc />
    public bool Applies(GitHookSite site) => true;

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        // The git directory is trusted as git reports it; the hooks folder and the scripts below it must not be links.
        var folder = site.Location.Directory;
        var gitDirectory = Path.GetDirectoryName(folder)!;
        return [.. hookNames.Select(hook => scripts.Add(
            gitDirectory, Path.Combine(folder, hook), Display(site, Path.Combine(folder, hook)), hook, afterHuskyLoader: false,
            hook == GitHooksStep.PreCommit ? InstalledItem.GitPreCommit : InstalledItem.GitPostCommit))];
    }

    /// <inheritdoc />
    public DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var folder = site.Location.Directory;
        var gitDirectory = Path.GetDirectoryName(folder)!;
        return DiagnosticResult.Combine(
            [.. hookNames.Select(hook => scripts.Inspect(gitDirectory, Path.Combine(folder, hook), Display(site, Path.Combine(folder, hook)), hook, afterHuskyLoader: false))]);
    }

    private static string Display(GitHookSite site, string path)
    {
        var relative = Path.GetRelativePath(site.RepositoryRoot, path);
        return relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathFullyQualified(relative)
            ? path
            : relative.Replace('\\', '/');
    }
}

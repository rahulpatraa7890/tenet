namespace Tenet.Core.Init;

/// <summary>
/// One way a repository runs its git hooks: husky, lefthook, the pre-commit framework, <c>core.hooksPath</c> or plain
/// <c>.git/hooks</c> (SPEC.md §7.11; Strategy, R-PAT-1). <c>tenet init</c> and <c>tenet uninstall</c> use the first setup
/// that applies.
/// </summary>
public interface IGitHookSetup
{
    /// <summary>True when the repository at <paramref name="site"/> uses this setup.</summary>
    bool Applies(GitHookSite site);

    /// <summary>Adds Tenet's call for each of <paramref name="hookNames"/> (<c>pre-commit</c>, <c>post-commit</c>) to this setup.</summary>
    IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames);

    /// <summary>
    /// Removes exactly what <see cref="Install"/> added for <paramref name="hookNames"/> (SPEC.md §7.15), and deletes a file
    /// it created when <paramref name="installed"/> lists it and nothing but Tenet's content is left in it.
    /// </summary>
    IReadOnlyList<InitMessage> Remove(GitHookSite site, IReadOnlyList<string> hookNames, IReadOnlySet<InstalledItem> installed);
}

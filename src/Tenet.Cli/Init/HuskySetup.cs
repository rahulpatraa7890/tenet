using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// husky (SPEC.md §7.11): git's <c>core.hooksPath</c> points at <c>.husky/_</c> (husky 9) or <c>.husky</c> (husky 8),
/// and the scripts in <c>.husky/</c> are the project's hooks. Tenet appends its line to <c>.husky/pre-commit</c> and
/// <c>.husky/post-commit</c>. A <c>.husky</c> folder with no hooks path yet (husky not installed in this clone) counts
/// too, because husky will take over the hooks path when it is installed.
/// </summary>
internal sealed class HuskySetup(HookScripts scripts) : IGitHookSetup
{
    private const string Folder = ".husky";
    private static readonly string[] HooksPaths = [".husky", ".husky/_"];

    /// <inheritdoc />
    public bool Applies(GitHookSite site) =>
        site.Location.ConfiguredPath is { } configured
            ? HooksPaths.Contains(configured.Replace('\\', '/').TrimEnd('/'), StringComparer.Ordinal)
            : Directory.Exists(Path.Combine(site.RepositoryRoot, Folder));

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames) =>
        [.. hookNames.Select(hook => scripts.Add(site.RepositoryRoot, Path.Combine(site.RepositoryRoot, Folder, hook), $"{Folder}/{hook}", hook))];
}

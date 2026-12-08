using Tenet.Core.Doctor;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// husky (SPEC.md §7.11): git's <c>core.hooksPath</c> points at <c>.husky/_</c> (husky 9) or <c>.husky</c> (husky 8),
/// written relative or absolute, and the scripts in <c>.husky/</c> are the project's hooks. Tenet adds its line to
/// <c>.husky/pre-commit</c> and <c>.husky/post-commit</c>, never to the folder husky generates (<c>.husky/_</c>). A
/// <c>.husky</c> folder with no hooks path yet (husky not installed in this clone) counts too, because husky takes over
/// the hooks path when it is installed; init then says so.
/// </summary>
internal sealed class HuskySetup(HookScripts scripts) : IGitHookSetup
{
    private const string Folder = ".husky";
    private const string GeneratedFolder = "_";

    /// <inheritdoc />
    public bool Applies(GitHookSite site)
    {
        if (site.Location.ConfiguredPath is null)
        {
            return Directory.Exists(Path.Combine(site.RepositoryRoot, Folder));
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var husky = Path.Combine(site.RepositoryRoot, Folder);
        var hooks = Path.TrimEndingDirectorySeparator(Path.GetFullPath(site.Location.Directory));
        return string.Equals(hooks, husky, comparison) || string.Equals(hooks, Path.Combine(husky, GeneratedFolder), comparison);
    }

    /// <inheritdoc />
    public DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var results = hookNames
            .Select(hook => scripts.Inspect(site.RepositoryRoot, Path.Combine(site.RepositoryRoot, Folder, hook), $"{Folder}/{hook}", hook, afterHuskyLoader: true))
            .ToList();
        if (site.Location.ConfiguredPath is null)
        {
            results.Add(DiagnosticResult.Warn(
                "husky is not installed in this clone (git's core.hooksPath is not set), so git does not run the .husky scripts.",
                "Install the project's dependencies (for example `npm install`) to set it up."));
        }

        return DiagnosticResult.Combine(results);
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var messages = hookNames
            .Select(hook => scripts.Add(site.RepositoryRoot, ScriptPath(site, hook), $"{Folder}/{hook}", hook, afterHuskyLoader: true, Item(hook)))
            .ToList();
        if (site.Location.ConfiguredPath is null)
        {
            messages.Add(new InitMessage(
                InitOutcome.Note,
                "husky is not installed in this clone yet (git's core.hooksPath is not set), so git does not run the "
                + ".husky scripts; install the project's dependencies (for example `npm install`) to set it up."));
        }

        return messages;
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Remove(GitHookSite site, IReadOnlyList<string> hookNames, IReadOnlySet<InstalledItem> installed) =>
        [.. hookNames.SelectMany(hook => scripts.Remove(site.RepositoryRoot, ScriptPath(site, hook), $"{Folder}/{hook}", hook, Item(hook), installed))];

    private static string ScriptPath(GitHookSite site, string hook) => Path.Combine(site.RepositoryRoot, Folder, hook);

    private static InstalledItem Item(string hook) => hook == GitHooksStep.PreCommit ? InstalledItem.HuskyPreCommit : InstalledItem.HuskyPostCommit;
}

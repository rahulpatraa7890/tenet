using Tenet.Core.Doctor;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// A <c>core.hooksPath</c> that no other hook manager owns (SPEC.md §7.11). Tenet adds its line to the scripts there,
/// but only when the folder is inside the repository: a hooks path elsewhere (a folder shared by all of the user's
/// repositories, or one a repository's config points anywhere) is outside what Tenet may write (R-SEC-6).
/// </summary>
internal sealed class HooksPathSetup(HookScripts scripts) : IGitHookSetup
{
    /// <inheritdoc />
    public bool Applies(GitHookSite site) => site.Location.ConfiguredPath is not null;

    /// <inheritdoc />
    public DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var folder = site.Location.Directory;
        if (RelativeInsideRepository(site) is not { } relative)
        {
            return DiagnosticResult.Warn(
                $"git runs hooks from {folder} (core.hooksPath), which is outside this repository, so Tenet does not check them.",
                "Make sure they run " + string.Join(" and ", hookNames.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` ({hook})")) + ".");
        }

        return DiagnosticResult.Combine([.. hookNames.Select(hook => scripts.Inspect(
            site.RepositoryRoot, Path.Combine(folder, hook), Path.Combine(relative, hook).Replace(Path.DirectorySeparatorChar, '/'), hook, afterHuskyLoader: false))]);
    }

    // The hooks folder relative to the repository root, or null when it is not below the root.
    private static string? RelativeInsideRepository(GitHookSite site)
    {
        var relative = Path.GetRelativePath(site.RepositoryRoot, site.Location.Directory);
        return relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathFullyQualified(relative)
            ? null
            : relative;
    }

    /// <inheritdoc />
    public IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames)
    {
        var folder = site.Location.Directory;
        if (RelativeInsideRepository(site) is not { } relative)
        {
            return
            [
                new InitMessage(
                    InitOutcome.Refused,
                    $"git runs hooks from {folder} (core.hooksPath), which is outside this repository, so Tenet did not "
                    + "change it. Add these lines to the hooks there yourself: "
                    + string.Join(", ", hookNames.Select(hook => $"`{HookCommand.For(HookToolName.Git, hook)}` in {hook}")) + "."),
            ];
        }

        return [.. hookNames.Select(hook => scripts.Add(
            site.RepositoryRoot, Path.Combine(folder, hook), Path.Combine(relative, hook).Replace(Path.DirectorySeparatorChar, '/'), hook,
            afterHuskyLoader: false, createdItem: null))];
    }
}

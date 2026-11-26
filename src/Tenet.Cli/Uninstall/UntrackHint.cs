namespace Tenet.Cli.Uninstall;

/// <summary>
/// How to untrack a file git tracks in some upper or lower case (<see cref="Tenet.Core.Git.IGitClient.IsTrackedAsync"/>).
/// <c>git rm --cached</c> needs the spelling in git's index, which can differ from Tenet's (a case-insensitive checkout),
/// so the hint points at the name <c>git ls-files</c> shows rather than naming one.
/// </summary>
internal static class UntrackHint
{
    /// <summary>The hint for the repository-relative <paramref name="path"/> (with <c>/</c>).</summary>
    public static string For(string path) =>
        $"Untrack it with `git rm --cached <name>`, using the name `git ls-files \":(icase){path}\"` shows.";
}

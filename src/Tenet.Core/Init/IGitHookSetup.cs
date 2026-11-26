using Tenet.Core.Doctor;

namespace Tenet.Core.Init;

/// <summary>
/// One way a repository runs its git hooks: husky, lefthook, the pre-commit framework, <c>core.hooksPath</c> or plain
/// <c>.git/hooks</c> (SPEC.md §7.11; Strategy, R-PAT-1). <c>tenet init</c> and <c>tenet doctor</c> use the first setup
/// that applies.
/// </summary>
public interface IGitHookSetup
{
    /// <summary>True when the repository at <paramref name="site"/> uses this setup.</summary>
    bool Applies(GitHookSite site);

    /// <summary>Adds Tenet's call for each of <paramref name="hookNames"/> (<c>pre-commit</c>, <c>post-commit</c>) to this setup.</summary>
    IReadOnlyList<InitMessage> Install(GitHookSite site, IReadOnlyList<string> hookNames);

    /// <summary>
    /// Checks, reading only, that this setup runs Tenet's call for each of <paramref name="hookNames"/> exactly as
    /// <see cref="Install"/> writes it, and that no line carrying Tenet's marker differs (SPEC.md §7.13, §7.14).
    /// </summary>
    DiagnosticResult Inspect(GitHookSite site, IReadOnlyList<string> hookNames);
}

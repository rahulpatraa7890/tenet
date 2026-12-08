using Tenet.Cli.Init;
using Tenet.Core.Config;
using Tenet.Core.Doctor;
using Tenet.Core.Git;
using Tenet.Core.Init;

namespace Tenet.Cli.Doctor;

/// <summary>
/// The git pre-commit and post-commit hooks run Tenet in the hook manager actually in use (SPEC.md §7.11, §7.14): the
/// same first-match list of <see cref="IGitHookSetup"/> as <c>tenet init</c> picks the manager, and that setup checks
/// its own files. Where git runs hooks comes from the hardened git client (§7.13).
/// </summary>
internal sealed class GitHooksDiagnostic(
    string repositoryRoot, IGitClient git, IRepoConfig repoConfig, IReadOnlyList<IGitHookSetup> setups) : IDiagnostic
{
    /// <inheritdoc />
    public string Name => "git-hooks";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var config = repoConfig.Load();
        if (!config.IsSuccess)
        {
            return DiagnosticResult.Warn("Not checked, because the repo config does not load.", "Fix the repo config first (see repo-config).");
        }

        var hooks = GitHooksStep.HookNames(config.Value.Hooks);
        if (hooks.Count == 0)
        {
            return DiagnosticResult.Ok("Off in the repo config (hooks.pre_commit and hooks.post_commit: false).");
        }

        var location = await git.HooksLocationAsync(cancellationToken).ConfigureAwait(false);
        if (!location.IsSuccess)
        {
            return DiagnosticResult.Fail($"git did not say where it runs hooks: {location.Error.Message}", "Check that git works in this repository.");
        }

        var site = new GitHookSite(repositoryRoot, location.Value);
        return setups.First(setup => setup.Applies(site)).Inspect(site, hooks);
    }
}

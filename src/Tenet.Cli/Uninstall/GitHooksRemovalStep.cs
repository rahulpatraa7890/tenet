using Tenet.Cli.Init;
using Tenet.Core.Git;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Takes Tenet's calls out of the git <c>pre-commit</c> and <c>post-commit</c> hooks (SPEC.md §7.15), through the same
/// <see cref="IGitHookSetup"/> init uses: the first that applies to the repository. Both hooks are cleaned whatever the
/// repo config says now, because it may have changed since init.
/// </summary>
internal sealed class GitHooksRemovalStep(IGitClient git, IReadOnlyList<IGitHookSetup> setups) : IUninstallStep
{
    private static readonly string[] HookNames = [GitHooksStep.PreCommit, GitHooksStep.PostCommit];

    /// <inheritdoc />
    public async Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken)
    {
        var location = await git.HooksLocationAsync(cancellationToken).ConfigureAwait(false);
        if (!location.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, $"Git hooks not changed: {location.Error.Message}")];
        }

        var site = new GitHookSite(context.RepositoryRoot, location.Value);
        return setups.First(setup => setup.Applies(site)).Remove(site, HookNames, context.Installed);
    }
}

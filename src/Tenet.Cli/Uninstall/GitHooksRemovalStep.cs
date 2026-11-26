using Tenet.Cli.Init;
using Tenet.Core.Git;
using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Takes Tenet's calls out of the git <c>pre-commit</c> and <c>post-commit</c> hooks (SPEC.md §7.15) in every
/// <see cref="IGitHookSetup"/> that holds them, not only the one in use now: a hook manager added after init must not
/// leave a line that calls Tenet. Both hooks are cleaned whatever the repo config says now.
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
        var messages = setups
            .SelectMany(setup => setup.Remove(site, HookNames, context.Installed))
            .Where(message => message.Outcome != InitOutcome.Unchanged)
            .ToList();
        return messages.Count > 0 ? messages : [new InitMessage(InitOutcome.Unchanged, "No git hook runs Tenet.")];
    }
}

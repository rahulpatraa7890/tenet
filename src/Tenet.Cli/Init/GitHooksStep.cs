using Tenet.Core.Git;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Adds Tenet's calls to the git <c>pre-commit</c> and <c>post-commit</c> hooks (SPEC.md §7.11), through the first
/// <see cref="IGitHookSetup"/> that applies to the repository: an existing hook manager gets Tenet's call added, never
/// replaced. <c>hooks.pre_commit</c> and <c>hooks.post_commit</c> in the repo config turn each one off.
/// </summary>
internal sealed class GitHooksStep(IGitClient git, IReadOnlyList<IGitHookSetup> setups) : IInitStep
{
    /// <summary>The git hook that can stop a commit.</summary>
    internal const string PreCommit = "pre-commit";
    /// <summary>The git hook that runs after a commit.</summary>
    internal const string PostCommit = "post-commit";

    /// <inheritdoc />
    public async Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken)
    {
        if (context.NoHooks)
        {
            return [new InitMessage(InitOutcome.Note, "Git hooks not written (--no-hooks).")];
        }

        string[] hooks =
        [
            .. context.Config.Hooks.PreCommit ? [PreCommit] : Array.Empty<string>(),
            .. context.Config.Hooks.PostCommit ? [PostCommit] : Array.Empty<string>(),
        ];
        if (hooks.Length == 0)
        {
            return [new InitMessage(InitOutcome.Note, "Git hooks not written (hooks.pre_commit and hooks.post_commit are off).")];
        }

        var location = await git.HooksLocationAsync(cancellationToken).ConfigureAwait(false);
        if (!location.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, $"Git hooks not written: {location.Error.Message}")];
        }

        var site = new GitHookSite(context.RepositoryRoot, location.Value);
        return setups.First(setup => setup.Applies(site)).Install(site, hooks);
    }
}

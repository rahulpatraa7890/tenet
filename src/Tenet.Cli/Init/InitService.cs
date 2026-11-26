using Tenet.Core.Config;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// <c>tenet init</c> (SPEC.md §2, §7.11; FR-16): makes sure the repo config exists and is valid, runs each step in
/// order, records what the steps created in <c>.tenet/installed.yml</c>, and ends with the closing notice. Init never
/// opens a network connection (R-SEC-14) and never replaces what is there; run twice, it changes nothing.
/// </summary>
internal sealed class InitService(
    string repositoryRoot,
    RepoConfigFile repoConfigFile,
    IRepoConfig repoConfig,
    IReadOnlyList<IInitStep> steps,
    InstalledRecord installedRecord,
    IInitStep closing)
{
    /// <summary>Runs init and returns its report.</summary>
    public async Task<IReadOnlyList<InitMessage>> RunAsync(bool noHooks, CancellationToken cancellationToken)
    {
        var created = repoConfigFile.Ensure(repositoryRoot);
        if (created.Outcome == InitOutcome.Refused)
        {
            return [created];
        }

        // An invalid repo config stops init before it writes anything else (SPEC.md §4: exit 2).
        var config = repoConfig.Load();
        if (!config.IsSuccess)
        {
            return [created, new InitMessage(InitOutcome.ConfigError, config.Error.Message)];
        }

        var messages = new List<InitMessage> { created };
        var context = new InitContext(repositoryRoot, config.Value, noHooks);
        foreach (var step in steps)
        {
            messages.AddRange(await step.RunAsync(context, cancellationToken).ConfigureAwait(false));
        }

        messages.Add(installedRecord.Update(repositoryRoot, [.. messages.SelectMany(message => message.Created).Distinct()]));
        messages.AddRange(await closing.RunAsync(context, cancellationToken).ConfigureAwait(false));
        return messages;
    }
}

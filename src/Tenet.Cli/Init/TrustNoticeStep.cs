using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// The notice <c>init</c> ends with (SPEC.md §7.11): the AI tool may ask the developer to trust or review the new hooks,
/// and a company policy can stop them from running.
/// </summary>
internal sealed class TrustNoticeStep : IInitStep
{
    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InitMessage>>(context.NoHooks
            ? []
            :
            [
                new InitMessage(
                    InitOutcome.Note,
                    "Your AI tool may ask you to trust this folder or review the new hooks before they run (Claude Code "
                    + "workspace trust, Codex hook review). A company policy such as managed-hooks-only can prevent them "
                    + "from running; `tenet doctor` checks the installation."),
            ]);
}

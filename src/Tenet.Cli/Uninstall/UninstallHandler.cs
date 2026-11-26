using Tenet.Core.Init;

namespace Tenet.Cli.Uninstall;

/// <summary>
/// Runs <see cref="UninstallService"/> and prints its report: what was removed on stdout, what was refused or kept for
/// the developer to handle on stderr (R-ERR-4). Exit codes per SPEC.md §4: 0 done, 1 something could not be done.
/// </summary>
internal sealed class UninstallHandler(UninstallService service, TextWriter output, TextWriter error)
{
    private const int Success = 0;
    private const int NotDone = 1;

    /// <summary>Runs uninstall and returns the exit code.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var messages = await service.RunAsync(cancellationToken).ConfigureAwait(false);
        foreach (var message in messages)
        {
            var (writer, label) = message.Outcome switch
            {
                InitOutcome.Changed => (output, "removed"),
                InitOutcome.Unchanged => (output, "ok"),
                InitOutcome.Note => (output, "note"),
                _ => (error, "refused"),
            };
            await writer.WriteLineAsync($"tenet uninstall: {label}: {message.Text}").ConfigureAwait(false);
        }

        return messages.Any(message => message.Outcome is InitOutcome.Refused or InitOutcome.ConfigError) ? NotDone : Success;
    }
}

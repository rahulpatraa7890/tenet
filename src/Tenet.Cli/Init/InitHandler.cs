using Tenet.Core.Init;
using Tenet.Core.Text;

namespace Tenet.Cli.Init;

/// <summary>
/// Runs <see cref="InitService"/> and prints its report: what was written on stdout, what was refused on stderr
/// (R-ERR-4). Exit codes per SPEC.md §4: 0 done, 1 something could not be written, 2 invalid repo config.
/// </summary>
internal sealed class InitHandler(InitService service, TextWriter output, TextWriter error)
{
    private const int Success = 0;
    private const int NotDone = 1;
    private const int ConfigError = 2;

    /// <summary>Runs init and returns the exit code.</summary>
    public async Task<int> RunAsync(bool noHooks, CancellationToken cancellationToken)
    {
        var messages = await service.RunAsync(noHooks, cancellationToken).ConfigureAwait(false);
        foreach (var message in messages)
        {
            var (writer, label) = message.Outcome switch
            {
                InitOutcome.Changed => (output, "added"),
                InitOutcome.Unchanged => (output, "ok"),
                InitOutcome.Note => (output, "note"),
                InitOutcome.Refused => (error, "refused"),
                _ => (error, "error"),
            };
            await writer.WriteLineAsync($"tenet init: {label}: {TerminalText.Escape(message.Text)}").ConfigureAwait(false);
        }

        return messages.Any(message => message.Outcome == InitOutcome.ConfigError) ? ConfigError
            : messages.Any(message => message.Outcome == InitOutcome.Refused) ? NotDone
            : Success;
    }
}

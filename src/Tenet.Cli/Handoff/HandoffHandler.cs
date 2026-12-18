using Tenet.Core.Handoff;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.Handoff;

/// <summary>
/// Runs <c>tenet handoff</c> (SPEC.md §2, §4, §7.10; FR-14; DECISIONS W4-f T5.4-5, T5.4-a7): prints the handoff of the
/// repository of the working directory, rendered from the database with the hooks' renderer, and writes nothing. With no
/// database yet it prints the no-session text. Exit 0 when printed; 1 for a busy database; 2 outside a Tenet repository
/// and for a setup error (an invalid config, a refused or newer database); 3 for any other failure.
/// </summary>
internal sealed class HandoffHandler
{
    private const string NoSession = "# Handoff\nNo session in the last 7 days.\n";

    private static readonly HashSet<ErrorCode> SetupErrors = [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, CancellationToken, Task<Result<IHandoffWriter?>>> open;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the writer for
    /// a repository root, null when it has no database yet, or fails with the config or database error.
    /// </summary>
    public HandoffHandler(
        TextWriter output, TextWriter error, Func<string> workingDirectory, Func<string, CancellationToken, Task<Result<IHandoffWriter?>>> open)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet handoff inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var writer = await open(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!writer.IsSuccess)
        {
            return await FailAsync(writer.Error).ConfigureAwait(false);
        }

        if (writer.Value is not { } handoff)
        {
            await output.WriteAsync(NoSession).ConfigureAwait(false);
            return VerbExitCode.Success;
        }

        // The rendered text is already escaped for a terminal (HandoffText): every control and format character is visible.
        var text = await handoff.RenderAsync(cancellationToken).ConfigureAwait(false);
        if (!text.IsSuccess)
        {
            return await FailAsync(text.Error).ConfigureAwait(false);
        }

        await output.WriteAsync(text.Value).ConfigureAwait(false);
        return VerbExitCode.Success;
    }

    private async Task<int> FailAsync(Error failure)
    {
        await error.WriteLineAsync("tenet handoff: " + TerminalText.Escape(failure.Message)).ConfigureAwait(false);
        return failure.Code == ErrorCode.DatabaseBusy ? VerbExitCode.NotDone
            : SetupErrors.Contains(failure.Code) ? VerbExitCode.UsageOrConfigError
            : VerbExitCode.InternalFailure;
    }
}

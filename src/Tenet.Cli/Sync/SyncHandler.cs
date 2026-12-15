using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Cli.Sync;

/// <summary>
/// Runs <c>tenet sync</c> on the repository of the working directory and maps the outcome to the exit codes of SPEC.md
/// §4 and §7.1 (R-PAT-5): 0 synced; 1 it could not be done (the database stayed locked, git failed); 2 no Tenet
/// repository here, a config error, or a refused database (tracked, linked, or in a submodule or nested repository).
/// </summary>
internal sealed class SyncHandler
{
    private static readonly HashSet<ErrorCode> ConfigErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly SyncRunner runner;

    public SyncHandler(TextWriter output, TextWriter error, Func<string> workingDirectory, SyncRunner runner)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(runner);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.runner = runner;
    }

    public async Task<int> RunAsync(bool history, CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet sync inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var synced = await runner.RunAsync(repoRoot, history, cancellationToken).ConfigureAwait(false);
        if (!synced.IsSuccess)
        {
            await error.WriteLineAsync($"tenet: sync failed: {synced.Error.Message.ReplaceLineEndings(" ")}").ConfigureAwait(false);
            return ConfigErrors.Contains(synced.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
        }

        foreach (var message in synced.Value)
        {
            await output.WriteLineAsync(message).ConfigureAwait(false);
        }

        return VerbExitCode.Success;
    }
}

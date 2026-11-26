using Tenet.Cli.Init;
using Tenet.Core.Doctor;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Doctor;

/// <summary>
/// The database <c>.tenet/tenet.db</c> opens, its schema is current and WAL mode is on (SPEC.md §5.7, §7.14). It is
/// only queried, so doctor never creates or migrates it; a <c>.tenet</c> folder or database file that is a link is
/// not opened at all. No database yet is fine: Tenet creates it when it first records something.
/// </summary>
/// <param name="repositoryRoot">The repository's top folder.</param>
/// <param name="inspector">Reads the database at <c>.tenet/tenet.db</c> of that repository.</param>
/// <param name="latestVersion">The newest schema version this Tenet knows (its number of migrations).</param>
internal sealed class DatabaseDiagnostic(string repositoryRoot, DatabaseInspector inspector, int latestVersion) : IDiagnostic
{
    private const string Label = ".tenet/tenet.db";

    /// <inheritdoc />
    public string Name => "database";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var folder = new DirectoryInfo(Path.Combine(repositoryRoot, ".tenet"));
        var file = new FileInfo(Path.Combine(folder.FullName, "tenet.db"));
        try
        {
            if (GuardedFiles.IsLink(folder) || GuardedFiles.IsLink(file))
            {
                return DiagnosticResult.Fail(
                    $"{Label} or its folder is a symbolic link, junction or other reparse point, so Tenet does not open it.",
                    "Replace the link with a real folder and file.");
            }

            if (!file.Exists)
            {
                return NotYet();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DiagnosticResult.Fail($"{Label} cannot be checked: {exception.Message}", "Check the folder's permissions.");
        }

        var state = await inspector.InspectAsync(cancellationToken).ConfigureAwait(false);
        if (!state.IsSuccess)
        {
            return state.Error.Code switch
            {
                ErrorCode.FileNotFound => NotYet(),
                ErrorCode.DatabaseBusy => DiagnosticResult.Warn($"{Label} is locked by another process.", "Run `tenet doctor` again in a moment."),
                _ => DiagnosticResult.Fail(
                    $"{Label} cannot be read: {state.Error.Message}",
                    $"Restore {Label} from a copy, or delete it so Tenet starts a new one (what it recorded so far is lost)."),
            };
        }

        var (version, journalMode) = state.Value;
        if (version > latestVersion)
        {
            return DiagnosticResult.Fail(
                $"{Label} is at schema version {version}, written by a newer Tenet (this one knows up to {latestVersion}).",
                "Install that version of Tenet or a newer one.");
        }

        if (version < latestVersion)
        {
            return DiagnosticResult.Warn(
                $"{Label} is at schema version {version}; this Tenet's is {latestVersion}.",
                "Nothing to do: Tenet upgrades it the next time it records a session or commit.");
        }

        return journalMode == "wal"
            ? DiagnosticResult.Ok($"{Label} opens, its schema is current (version {version}) and WAL mode is on.")
            : DiagnosticResult.Warn(
                $"{Label} is in {journalMode} journal mode, not WAL, so hooks may wait for each other.",
                "Nothing to do: Tenet turns WAL on the next time it writes to the database.");
    }

    private static DiagnosticResult NotYet() =>
        DiagnosticResult.Ok($"No database yet; Tenet creates {Label} when it first records a session or commit.");
}

using Tenet.Cli.Init;
using Tenet.Core.Doctor;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Doctor;

/// <summary>
/// The database <c>.tenet/tenet.db</c> opens, its schema is current and WAL mode is on (SPEC.md §5.7, §7.14), and doctor
/// changes no byte of it. A repository can plant its own database (§5.7), so, before anything is opened: a
/// <c>.tenet</c> folder or a database file (<c>tenet.db</c>, <c>-wal</c>, <c>-shm</c>, <c>-journal</c>) that is a link
/// fails, and so does everything <see cref="CommittedFileGuard"/> refuses (a file git tracks under any spelling, a
/// submodule or nested repository at <c>.tenet</c>, a short name that cannot be read); and when a <c>-wal</c>,
/// <c>-shm</c> or <c>-journal</c> file exists the database is in use or was not closed cleanly, so it is not opened at
/// all (opening it could checkpoint a WAL or roll back a journal). Otherwise it is read immutable
/// (<see cref="DatabaseInspector"/>). No database yet is fine.
/// </summary>
/// <param name="repositoryRoot">The repository's top folder.</param>
/// <param name="guard">The git-tracked check of SPEC.md §5.7 shared with session-start, post-commit and sync.</param>
/// <param name="inspector">Reads the database at <c>.tenet/tenet.db</c> of that repository.</param>
/// <param name="latestVersion">The newest schema version this Tenet knows (its number of migrations).</param>
internal sealed class DatabaseDiagnostic(string repositoryRoot, CommittedFileGuard guard, DatabaseInspector inspector, int latestVersion) : IDiagnostic
{
    private const string Label = ".tenet/tenet.db";

    /// <inheritdoc />
    public string Name => "database";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        // The database first, then its -wal, -shm and -journal files.
        var folder = new DirectoryInfo(Path.Combine(repositoryRoot, TenetFolder.Name));
        var entries = TenetFolder.DatabaseFiles.Select(file => new FileInfo(Path.Combine(repositoryRoot, file))).ToList();
        try
        {
            if (GuardedFiles.IsLink(folder) || entries.Any(GuardedFiles.IsLink))
            {
                return DiagnosticResult.Fail(
                    $"{Label}, one of its -wal, -shm or -journal files, or the .tenet folder is a symbolic link, junction or "
                    + "other reparse point, so Tenet does not open it.",
                    "Replace the link with a real folder or file.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DiagnosticResult.Fail($"{Label} cannot be checked: {exception.Message}", "Check the folder's permissions.");
        }

        var committed = await guard.CheckAsync(TenetFolder.DatabaseFiles, cancellationToken).ConfigureAwait(false);
        if (!committed.IsSuccess)
        {
            // The guard's message names the reason (a tracked file, a submodule or nested repository, a short name Windows
            // could not give) and ends with what to do about it, so the hint points to it rather than guessing the case.
            return committed.Error.Code == ErrorCode.ConfigInvalid
                ? DiagnosticResult.Fail(
                    committed.Error.Message,
                    "Do what the message says, then run `tenet doctor` again.")
                : DiagnosticResult.Fail(
                    $"git could not say whether it tracks {Label}: {committed.Error.Message}",
                    "Check that git works in this repository.");
        }

        // A -wal or -journal created between this check and the open below does no harm: the immutable connection never
        // reads, applies or rolls back such a file.
        if (entries.Skip(1).Any(entry => entry.Exists))
        {
            return DiagnosticResult.Warn(
                $"{Label} has a -wal, -shm or -journal file beside it: it is in use, or was not closed cleanly, so doctor did not open it.",
                "Run `tenet doctor` again when no AI session or git hook is running.");
        }

        if (!entries[0].Exists)
        {
            return NotYet();
        }

        Result<DatabaseState> state;
        try
        {
            state = await inspector.InspectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteLibraryUnavailableException)
        {
            // An installation problem: a failed check with its fix (SPEC.md §7.14), so doctor still prints every other check.
            return DiagnosticResult.Fail(
                $"{Label} cannot be opened: the native SQLite library e_sqlite3 could not be loaded.",
                "Reinstall Tenet with every file of its release archive: e_sqlite3.dll (Windows), libe_sqlite3.so (Linux) or "
                + "libe_sqlite3.dylib (macOS) must be beside the tenet executable.");
        }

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

        var (version, walMode) = state.Value;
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

        return walMode
            ? DiagnosticResult.Ok($"{Label} opens, its schema is current (version {version}) and WAL mode is on.")
            : DiagnosticResult.Warn(
                $"{Label} is not in WAL mode, so hooks may wait for each other.",
                "Nothing to do: Tenet turns WAL on the next time it writes to the database.");
    }

    private static DiagnosticResult NotYet() =>
        DiagnosticResult.Ok($"No database yet; Tenet creates {Label} when it first records a session or commit.");
}

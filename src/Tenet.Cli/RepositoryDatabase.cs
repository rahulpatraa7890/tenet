using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli;

/// <summary>
/// Opens a repository's <c>.tenet/tenet.db</c> for a verb or hook (SPEC.md §5.7): refused when it or a journal file is a
/// link, and, when asked, when git tracks it or <c>.tenet</c> is a submodule or nested repository; then migrated.
/// </summary>
internal static class RepositoryDatabase
{
    /// <summary>
    /// The migrated database of <paramref name="repoRoot"/>, whose connections wait at most <paramref name="busyTimeout"/>
    /// for a lock; git runs through <paramref name="gitRunner"/>, by the full path <paramref name="executables"/> finds in PATH (DECISIONS G4-b). Fails with the link, tracked-file or database error.
    /// </summary>
    public static async Task<Result<ISqliteConnectionFactory>> OpenAsync(
        string repoRoot, TimeSpan busyTimeout, IProcessRunner gitRunner, IExecutableLocator executables, bool checkTracked, IClock clock, CancellationToken cancellationToken)
    {
        var database = TenetFolder.DatabasePath(repoRoot);
        if (!database.IsSuccess)
        {
            return Result<ISqliteConnectionFactory>.Failure(database.Error);
        }

        // SPEC.md §5.7: a database a repository committed, or one in a submodule or nested repository at .tenet, is refused
        // before any connection opens it.
        if (checkTracked)
        {
            var committed = await new CommittedFileGuard(new GitIndex(gitRunner, executables, repoRoot), new Win32ShortNames(), repoRoot)
                .CheckAsync(TenetFolder.DatabaseFiles, cancellationToken).ConfigureAwait(false);
            if (!committed.IsSuccess)
            {
                return Result<ISqliteConnectionFactory>.Failure(committed.Error);
            }
        }

        HookDiagnostics.Mark("guard-done");
        var connections = new SqliteConnectionFactory(database.Value, busyTimeout);
        await using (var probe = await connections.OpenWithoutJournalChangeAsync(cancellationToken).ConfigureAwait(false))
        {
            HookDiagnostics.Mark("sqlite-first-open");
        }

        var migrated = await new MigrationRunner(connections, clock, TenetMigrations.CreateReader().Read())
            .MigrateAsync(cancellationToken).ConfigureAwait(false);
        HookDiagnostics.Mark("migrated");
        return migrated.IsSuccess ? Result<ISqliteConnectionFactory>.Success(connections) : Result<ISqliteConnectionFactory>.Failure(migrated.Error);
    }

    /// <summary>
    /// As <see cref="OpenAsync"/> with the default busy timeout and the git-tracked check, but null when
    /// <paramref name="repoRoot"/> has no database yet, which is then not created: for the verbs that only change what is
    /// already stored (<c>tenet wrong</c>, <c>tenet rule mode</c>; DECISIONS W4-d T4.9).
    /// </summary>
    public static async Task<Result<ISqliteConnectionFactory?>> OpenExistingAsync(
        string repoRoot, IProcessRunner gitRunner, IExecutableLocator executables, IClock clock, CancellationToken cancellationToken)
    {
        var database = TenetFolder.DatabasePath(repoRoot);
        if (!database.IsSuccess)
        {
            return Result<ISqliteConnectionFactory?>.Failure(database.Error);
        }

        if (!File.Exists(database.Value))
        {
            return Result<ISqliteConnectionFactory?>.Success(null);
        }

        var opened = await OpenAsync(repoRoot, SqliteConnectionFactory.DefaultBusyTimeout, gitRunner, executables, checkTracked: true, clock, cancellationToken)
            .ConfigureAwait(false);
        return opened.IsSuccess ? Result<ISqliteConnectionFactory?>.Success(opened.Value) : Result<ISqliteConnectionFactory?>.Failure(opened.Error);
    }
}

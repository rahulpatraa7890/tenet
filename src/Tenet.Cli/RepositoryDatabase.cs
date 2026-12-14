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

        var connections = new SqliteConnectionFactory(database.Value, busyTimeout);
        var migrated = await new MigrationRunner(connections, clock, TenetMigrations.CreateReader().Read())
            .MigrateAsync(cancellationToken).ConfigureAwait(false);
        return migrated.IsSuccess ? Result<ISqliteConnectionFactory>.Success(connections) : Result<ISqliteConnectionFactory>.Failure(migrated.Error);
    }
}

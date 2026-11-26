using Microsoft.Extensions.Logging;
using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Commits;
using Tenet.Capture.Ingest;
using Tenet.Capture.Sync;
using Tenet.Core.Config;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Hooks.Capture;
using Tenet.Profiles.Models;

namespace Tenet.Cli;

/// <summary>
/// The capture object graph of one repository (R-PAT-11), shared by the hooks and <c>tenet sync</c>: its repo config,
/// redactor, database (migrated), hardened git client and log. Disposing it closes the log file.
/// </summary>
internal sealed class RepositoryGraph : IDisposable
{
    private static readonly Error TrackedDatabase = new(
        ErrorCode.ConfigInvalid,
        "the Tenet database .tenet/tenet.db (or one of its journal files) is tracked by git. A repository is untrusted, so Tenet does not open a database it committed; remove it from git (git rm --cached) and run Tenet again.");

    private readonly ILoggerFactory loggers;

    private RepositoryGraph(RepoConfig config, ILoggerFactory loggers, AgentSessionCapture session, RepositorySync sync, PostCommitCapture postCommit)
    {
        Config = config;
        this.loggers = loggers;
        Session = session;
        Sync = sync;
        PostCommit = postCommit;
    }

    /// <summary>The repository's validated config (SPEC.md §5.2).</summary>
    public RepoConfig Config { get; }

    /// <summary>The capture of an AI tool hook call's session.</summary>
    public AgentSessionCapture Session { get; }

    /// <summary>Plain <c>tenet sync</c> of the repository.</summary>
    public RepositorySync Sync { get; }

    /// <summary>The post-commit hook's work.</summary>
    public PostCommitCapture PostCommit { get; }

    /// <summary>
    /// Builds the graph for the repository at <paramref name="repoRoot"/> (which has <c>.tenet/</c>): database
    /// connections wait at most <paramref name="busyTimeout"/> for a lock (SPEC.md §5.7), and git runs through
    /// <paramref name="gitRunner"/>, which carries the time limit (R-PERF-4). The database is refused when it or a journal
    /// file is a link, and, when <paramref name="checkTracked"/>, when git tracks it (SPEC.md §5.7: session-start,
    /// post-commit and sync only, so edit-time hooks start no git process). Fails with the config, link or database
    /// error; nothing is written then.
    /// </summary>
    public static async Task<Result<RepositoryGraph>> OpenAsync(
        string repoRoot, TimeSpan busyTimeout, IProcessRunner gitRunner, bool checkTracked, CancellationToken cancellationToken)
    {
        var config = new YamlRepoConfig(repoRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<RepositoryGraph>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<RepositoryGraph>.Failure(redactor.Error);
        }

        var database = TenetFolder.DatabasePath(repoRoot);
        if (!database.IsSuccess)
        {
            return Result<RepositoryGraph>.Failure(database.Error);
        }

        // SPEC.md §5.7: a database a repository committed is refused before any connection opens it.
        var git = new GitClient(gitRunner, repoRoot);
        if (checkTracked)
        {
            var tracked = await AnyDatabaseFileTrackedAsync(git, repoRoot, cancellationToken).ConfigureAwait(false);
            if (!tracked.IsSuccess || tracked.Value)
            {
                return Result<RepositoryGraph>.Failure(tracked.IsSuccess ? TrackedDatabase : tracked.Error);
            }
        }

        IClock clock = new SystemClock();
        var connections = new SqliteConnectionFactory(database.Value, busyTimeout);
        var migrated = await new MigrationRunner(connections, clock, TenetMigrations.CreateReader().Read())
            .MigrateAsync(cancellationToken).ConfigureAwait(false);
        if (!migrated.IsSuccess)
        {
            return Result<RepositoryGraph>.Failure(migrated.Error);
        }

        var loggers = CompositionRoot.CreateLoggerFactory(repoRoot, redactor.Value, clock);
        var sessions = new SqliteSessionStore(connections);
        var ingest = new TranscriptIngest(
            new ClaudeCodeTranscriptParser(), redactor.Value, sessions, new SqliteCaptureBatchStore(connections), loggers.CreateLogger<TranscriptIngest>());
        var commits = new CommitRecorder(git, redactor.Value, new SqliteCommitStore(connections), loggers.CreateLogger<CommitRecorder>());
        var session = new AgentSessionCapture(
            repoRoot, sessions, ingest, new SessionModelResolver(ModelResolutionSteps.InSpecOrder()), redactor.Value, clock);
        var sync = new RepositorySync(sessions, ingest, commits, redactor.Value, clock);

        return Result<RepositoryGraph>.Success(new RepositoryGraph(
            config.Value, loggers, session, sync, new PostCommitCapture(commits)));
    }

    public void Dispose() => loggers.Dispose();

    // Only a file on disk can be opened, so only those are asked about: usually tenet.db alone, and none before Tenet
    // first creates it. Each question is one git ls-files, so a hook spends no git process on files that are absent.
    private static async Task<Result<bool>> AnyDatabaseFileTrackedAsync(IGitClient git, string repoRoot, CancellationToken cancellationToken)
    {
        foreach (var file in TenetFolder.DatabaseFiles.Where(file => File.Exists(Path.Combine(repoRoot, file))))
        {
            var tracked = await git.IsTrackedAsync(file, cancellationToken).ConfigureAwait(false);
            if (!tracked.IsSuccess || tracked.Value)
            {
                return tracked;
            }
        }

        return Result<bool>.Success(false);
    }
}

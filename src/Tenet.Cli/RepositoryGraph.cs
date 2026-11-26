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
    private readonly ILoggerFactory loggers;

    private RepositoryGraph(RepoConfig config, ILoggerFactory loggers, AgentSessionCapture session, RepositorySync sync, PostCommitCapture postCommit, SessionStartCapture sessionStart)
    {
        Config = config;
        this.loggers = loggers;
        Session = session;
        Sync = sync;
        PostCommit = postCommit;
        SessionStart = sessionStart;
    }

    /// <summary>The repository's validated config (SPEC.md §5.2).</summary>
    public RepoConfig Config { get; }

    /// <summary>The capture of an AI tool hook call's session.</summary>
    public AgentSessionCapture Session { get; }

    /// <summary>Plain <c>tenet sync</c> of the repository.</summary>
    public RepositorySync Sync { get; }

    /// <summary>The post-commit hook's work.</summary>
    public PostCommitCapture PostCommit { get; }

    /// <summary>The session-start hook's work.</summary>
    public SessionStartCapture SessionStart { get; }

    /// <summary>
    /// Builds the graph for the repository at <paramref name="repoRoot"/> (which has <c>.tenet/</c>): database
    /// connections wait at most <paramref name="busyTimeout"/> for a lock (SPEC.md §5.7) and every git process at most
    /// <paramref name="gitTimeout"/> (R-PERF-4). Fails with the config, link or database error; nothing is written then.
    /// </summary>
    public static async Task<Result<RepositoryGraph>> OpenAsync(
        string repoRoot, TimeSpan busyTimeout, TimeSpan gitTimeout, CancellationToken cancellationToken)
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

        var attributes = TenetFolder.EnsureEmptyAttributesFile(repoRoot);
        if (!attributes.IsSuccess)
        {
            return Result<RepositoryGraph>.Failure(attributes.Error);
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
        var git = new GitClient(new TimeoutProcessRunner(new SystemProcessRunner(), gitTimeout), repoRoot, attributes.Value);
        var commits = new CommitRecorder(git, redactor.Value, new SqliteCommitStore(connections), loggers.CreateLogger<CommitRecorder>());
        var session = new AgentSessionCapture(
            repoRoot, sessions, ingest, new SessionModelResolver(ModelResolutionSteps.InSpecOrder()), redactor.Value, clock);
        var sync = new RepositorySync(sessions, ingest, commits, redactor.Value, clock);

        return Result<RepositoryGraph>.Success(new RepositoryGraph(
            config.Value, loggers, session, sync, new PostCommitCapture(commits), new SessionStartCapture(repoRoot, session, sync)));
    }

    public void Dispose() => loggers.Dispose();
}

using Microsoft.Extensions.Logging;
using Tenet.Agent.Backtests;
using Tenet.Agent.Clustering;
using Tenet.Agent.Corrections;
using Tenet.Agent.Generation;
using Tenet.Agent.Learning;
using Tenet.Agent.Llm;
using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Commits;
using Tenet.Capture.History;
using Tenet.Capture.Ingest;
using Tenet.Capture.Sync;
using Tenet.Checks.AstGrep;
using Tenet.Checks.RuleFiles;
using Tenet.Cli.Init;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Hooks.Capture;
using Tenet.Hooks.Learning;
using Tenet.Profiles.Models;

namespace Tenet.Cli;

/// <summary>
/// The object graph of one repository (R-PAT-11), shared by the hooks, <c>tenet sync</c> and <c>tenet learn</c>: its repo
/// config, redactor, database (migrated), hardened git client and log. Disposing it closes the log file.
/// </summary>
internal sealed class RepositoryGraph : IDisposable
{
    // ast-grep runs of rule generation in learn have the limit of tenet backtest (R-PERF-4; DECISIONS P3-6 (m), P3-7).
    private static readonly TimeSpan AstGrepTimeout = TimeSpan.FromSeconds(60);

    private readonly ILoggerFactory loggers;
    private readonly Func<IClaudeHome, RepositorySync> sync;
    private readonly Parts parts;

    private RepositoryGraph(
        RepoConfig config,
        ILoggerFactory loggers,
        AgentSessionCapture session,
        Func<IClaudeHome, RepositorySync> sync,
        PostCommitCapture postCommit,
        Parts parts)
    {
        Config = config;
        this.loggers = loggers;
        Session = session;
        this.sync = sync;
        PostCommit = postCommit;
        this.parts = parts;
    }

    /// <summary>The repository's validated config (SPEC.md §5.2).</summary>
    public RepoConfig Config { get; }

    /// <summary>The capture of an AI tool hook call's session.</summary>
    public AgentSessionCapture Session { get; }

    /// <summary>The post-commit hook's work.</summary>
    public PostCommitCapture PostCommit { get; }

    /// <summary>
    /// Builds the graph for the repository at <paramref name="repoRoot"/> (which has <c>.tenet/</c>): database
    /// connections wait at most <paramref name="busyTimeout"/> for a lock (SPEC.md §5.7), and git runs through
    /// <paramref name="gitRunner"/>, which carries the time limit (R-PERF-4). The database is refused when it or a journal
    /// file is a link, and, when <paramref name="checkTracked"/>, when git tracks it or <c>.tenet</c> is a submodule or
    /// nested repository (SPEC.md §5.7: session-start, post-commit and sync only, so edit-time hooks start no git
    /// process). Fails with the config, link or database error; nothing is written then.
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

        // SPEC.md §5.7: a database a repository committed, or one in a submodule or nested repository at .tenet, is refused
        // before any connection opens it.
        var git = new GitClient(gitRunner, repoRoot);
        if (checkTracked)
        {
            var committed = await new CommittedFileGuard(new GitIndex(gitRunner, repoRoot), new Win32ShortNames(), repoRoot)
                .CheckAsync(TenetFolder.DatabaseFiles, cancellationToken).ConfigureAwait(false);
            if (!committed.IsSuccess)
            {
                return Result<RepositoryGraph>.Failure(committed.Error);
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
        var reader = new SessionReader(sessions, ingest, redactor.Value, clock);
        RepositorySync Sync(IClaudeHome claudeHome) => new(
            sessions,
            reader,
            commits,
            claudeHome,
            new HistoryImporter(
                sessions,
                reader,
                new HistoryTranscripts(claudeHome, loggers.CreateLogger<HistoryTranscripts>()),
                commits,
                redactor.Value,
                clock,
                config.Value.Learning.HistoryDays),
            loggers.CreateLogger<RepositorySync>());

        return Result<RepositoryGraph>.Success(new RepositoryGraph(
            config.Value, loggers, session, Sync, new PostCommitCapture(commits), new Parts(repoRoot, connections, redactor.Value, git, gitRunner, clock)));
    }

    /// <summary>
    /// <c>tenet sync</c> of the repository, with or without <c>--history</c>; it reopens stored transcripts and finds history
    /// transcripts only under the projects folder of <paramref name="claudeHome"/> (SPEC.md §7.1, §7.18).
    /// </summary>
    public RepositorySync Sync(IClaudeHome claudeHome) => sync(claudeHome);

    /// <summary>
    /// One <c>tenet learn</c> run over <paramref name="clients"/> (SPEC.md §9; DECISIONS P2-32, P3-7): the learn lease, the
    /// silent detector, the chat detector, the clusterer and rule generation (generate, backtest, C5 labels, store), with
    /// ast-grep from <paramref name="astGrep"/>. The run's LLM usage goes through the tally of the cost line and renews the
    /// lease, as does each commit the silent detector stores and each candidate stored.
    /// </summary>
    public LearnService Learn(LlmClients clients, AstGrepPaths astGrep)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(astGrep);
        var (_, connections, redactor, git, _, clock) = parts;
        var learning = Config.Learning;
        var lease = LearnLease.Create(new SqliteLeaseStore(connections), clock);
        var tally = new LlmUsageTally(new SqliteLlmUsageStore(connections));
        var runner = new LlmCallRunner(
            clients, PromptLoader.ForTenet(), new SqliteLlmResultStore(connections), new LeaseRenewingUsageStore(tally, lease), redactor, clock);
        var corrections = new SqliteCorrectionStore(connections);
        var silent = new SilentGitCorrectionDetector(
            new LeaseRenewingCommitScanStore(new SqliteCommitStore(connections), lease),
            new SqliteAiEditStore(connections),
            corrections,
            git,
            redactor,
            CompositionRoot.CreateNoiseFilterChain(learning.MaxCorrectionLines),
            clock,
            loggers.CreateLogger<SilentGitCorrectionDetector>());
        var chat = new ChatCorrectionDetector(
            new SqliteEventStore(connections), corrections, runner, redactor, clock, learning.MaxCorrectionLines, loggers.CreateLogger<ChatCorrectionDetector>());
        var clusters = new SqliteClusterStore(connections);
        var clusterer = new LlmClusterer(
            corrections,
            clusters,
            runner,
            redactor,
            clock,
            loggers.CreateLogger<LlmClusterer>(),
            learning.ClusterThreshold,
            learning.MaxCorrectionLines);
        return new LearnService(
            lease, silent, chat, clusterer, Proposer(lease, runner, corrections, clusters, astGrep), tally, loggers.CreateLogger<LearnService>());
    }

    // Rule generation in learn (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7): its git calls run through the
    // graph's git runner and its ast-grep runs have the 60 s limit of tenet backtest (P3-6 (m)); stored candidates renew the
    // lease.
    private CandidateProposer Proposer(
        LearnLease lease, LlmCallRunner runner, SqliteCorrectionStore corrections, SqliteClusterStore clusters, AstGrepPaths astGrep)
    {
        var (repoRoot, connections, redactor, git, gitRunner, _) = parts;
        var learning = Config.Learning;
        var files = new GuardedFiles();
        var engine = new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), AstGrepTimeout), astGrep);
        var parser = new CandidateRuleParser();
        var generator = new LlmRuleGenerator(
            corrections,
            clusters,
            runner,
            new RuleValidationLadder(parser, engine),
            parser,
            redactor,
            loggers.CreateLogger<LlmRuleGenerator>(),
            learning.MaxGenerationAttempts,
            learning.MaxCorrectionLines);
        var backtester = new Backtester(
            git, git, new GitIndex(gitRunner, repoRoot), engine, repoRoot, learning.BacktestCommits, loggers.CreateLogger<Backtester>(), BacktestLimits.Default);
        return new CandidateProposer(
            clusters,
            generator,
            backtester,
            new LlmBacktestJudge(runner, files, repoRoot, redactor),
            new LeaseRenewingRuleCandidateStore(new SqliteRuleCandidateStore(connections), lease),
            new YamlRuleFileStore(repoRoot, files),
            lease,
            redactor,
            loggers.CreateLogger<CandidateProposer>());
    }

    /// <summary>
    /// The start of a detached <c>tenet learn</c> after the Stop and post-commit hooks, through <paramref name="starter"/>,
    /// when the repository's <c>learning.auto</c> is on (SPEC.md §3.1; DECISIONS P2-32 (e)).
    /// </summary>
    public DetachedLearnStart LearnStart(IDetachedTenetStarter starter) =>
        new(starter, parts.RepoRoot, Config.Learning.Auto, loggers.CreateLogger<DetachedLearnStart>());

    /// <summary>A logger writing to this repository's redacted log (SPEC.md §5.9).</summary>
    public ILogger<T> CreateLogger<T>() => loggers.CreateLogger<T>();

    public void Dispose() => loggers.Dispose();

    // What learn and the learn start are built from.
    private sealed record Parts(
        string RepoRoot, ISqliteConnectionFactory Connections, IRedactor Redactor, GitClient Git, IProcessRunner GitRunner, IClock Clock);
}

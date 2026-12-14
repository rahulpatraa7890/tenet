using Microsoft.Extensions.Logging;
using Tenet.Agent.Backtests;
using Tenet.Agent.Clustering;
using Tenet.Agent.Corrections;
using Tenet.Agent.Generation;
using Tenet.Agent.Learning;
using Tenet.Agent.Llm;
using Tenet.Agent.Review;
using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Commits;
using Tenet.Capture.History;
using Tenet.Capture.Ingest;
using Tenet.Capture.Sync;
using Tenet.Checks.AstGrep;
using Tenet.Checks.Conflicts;
using Tenet.Checks.RuleFiles;
using Tenet.Checks.RuleTests;
using Tenet.Cli.Editing;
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
using Tenet.Handoff.AgentsBlock;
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
            config.Value, loggers, session, Sync, new PostCommitCapture(commits), new Parts(repoRoot, connections, redactor.Value, git, clock)));
    }

    /// <summary>
    /// <c>tenet sync</c> of the repository, with or without <c>--history</c>; it reopens stored transcripts and finds history
    /// transcripts only under the projects folder of <paramref name="claudeHome"/> (SPEC.md §7.1, §7.18).
    /// </summary>
    public RepositorySync Sync(IClaudeHome claudeHome) => sync(claudeHome);

    /// <summary>
    /// One <c>tenet learn</c> run over <paramref name="clients"/> (SPEC.md §9; DECISIONS P2-32): the learn lease, the
    /// silent detector, the chat detector and the clusterer. The run's LLM usage goes through the tally of the cost line
    /// and renews the lease, as does each commit the silent detector stores.
    /// </summary>
    public LearnService Learn(LlmClients clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        var (_, connections, redactor, git, clock) = parts;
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
        var clusterer = new LlmClusterer(
            corrections,
            new SqliteClusterStore(connections),
            runner,
            redactor,
            clock,
            loggers.CreateLogger<LlmClusterer>(),
            learning.ClusterThreshold,
            learning.MaxCorrectionLines);
        return new LearnService(lease, silent, chat, clusterer, tally, loggers.CreateLogger<LearnService>());
    }

    /// <summary>
    /// The start of a detached <c>tenet learn</c> after the Stop and post-commit hooks, through <paramref name="starter"/>,
    /// when the repository's <c>learning.auto</c> is on (SPEC.md §3.1; DECISIONS P2-32 (e)).
    /// </summary>
    public DetachedLearnStart LearnStart(IDetachedTenetStarter starter) =>
        new(starter, parts.RepoRoot, Config.Learning.Auto, loggers.CreateLogger<DetachedLearnStart>());

    /// <summary>
    /// <c>tenet review</c> of the repository (SPEC.md §7.7; DECISIONS P3-9): the rule files, the ast-grep at
    /// <paramref name="astGrep"/> (each run limited to <paramref name="astGrepTimeout"/>), the hardened git client for
    /// <c>user.name</c>, the database, the AGENTS.md block writer, <c>$EDITOR</c> read from <paramref name="variables"/> and
    /// run through <paramref name="interactive"/>, and the backtester of an edited rule with the limits of <c>tenet backtest</c>
    /// (each git call and ast-grep run limited to <paramref name="backtestTimeout"/>; P3-9 (v)). No LLM.
    /// </summary>
    public ReviewService Review(
        AstGrepPaths astGrep, TimeSpan astGrepTimeout, TimeSpan backtestTimeout, IEnvironmentVariables variables, IInteractiveProcessRunner interactive)
    {
        var (repoRoot, connections, redactor, git, clock) = parts;
        var files = new GuardedFiles();
        var ruleFiles = new YamlRuleFileStore(repoRoot, files);
        var engine = new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), astGrepTimeout), astGrep);
        var parser = new CandidateRuleParser();
        var candidates = new SqliteRuleCandidateStore(connections);
        var materials = new ReviewMaterials(new SqliteCorrectionStore(connections));
        var conflicts = new RuleConflictChecker(ruleFiles, engine);
        var approval = new RuleApproval(
            candidates,
            materials,
            new ApprovalDraft(git, ruleFiles, parser, clock, Config.Rules.InitialMode),
            conflicts,
            new RuleTester(engine),
            ruleFiles,
            ruleFiles,
            new ApprovedRulesRefresh(ruleFiles, new SqliteRuleIndex(connections), new AgentsBlockWriter(repoRoot, ruleFiles, files, redactor), redactor),
            redactor);
        var editing = new CandidateEditing(
            candidates,
            materials,
            new ExternalTextEditor(repoRoot, variables, interactive, files, new GuardedDeletions()),
            new CandidateEditDocument(),
            new RuleValidationLadder(parser, engine),
            conflicts,
            EditBacktester(astGrep, backtestTimeout),
            redactor);
        return new ReviewService(candidates, materials, conflicts, approval, editing, redactor);
    }

    // The backtester of `tenet backtest` (SPEC.md §7.6; DECISIONS P3-6 (m)): hardened git and ast-grep, each process with
    // its own time limit, learning.backtest_commits and the default read limits; it makes no LLM call.
    private Backtester EditBacktester(AstGrepPaths astGrep, TimeSpan timeout)
    {
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), timeout);
        var git = new GitClient(runner, parts.RepoRoot);
        return new Backtester(
            git,
            git,
            new GitIndex(runner, parts.RepoRoot),
            new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), timeout), astGrep),
            parts.RepoRoot,
            Config.Learning.BacktestCommits,
            loggers.CreateLogger<Backtester>(),
            BacktestLimits.Default);
    }

    /// <summary>A logger writing to this repository's redacted log (SPEC.md §5.9).</summary>
    public ILogger<T> CreateLogger<T>() => loggers.CreateLogger<T>();

    public void Dispose() => loggers.Dispose();

    // What learn and the learn start are built from.
    private sealed record Parts(string RepoRoot, ISqliteConnectionFactory Connections, IRedactor Redactor, IGitClient Git, IClock Clock);
}

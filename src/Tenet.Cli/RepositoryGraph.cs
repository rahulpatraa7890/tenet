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
using Tenet.Checks.FailureMessages;
using Tenet.Checks.HitFilters;
using Tenet.Checks.Health;
using Tenet.Checks.RuleFiles;
using Tenet.Checks.RuleTests;
using Tenet.Checks.Runs;
using Tenet.Checks.Targets;
using Tenet.Cli.Editing;
using Tenet.Cli.Init;
using Tenet.Cli.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Generation;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Handoff.AgentsBlock;
using Tenet.Hooks;
using Tenet.Hooks.Capture;
using Tenet.Hooks.Checks;
using Tenet.Hooks.Learning;
using Tenet.Profiles.Attribution;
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
    /// <paramref name="gitRunner"/>, which carries the time limit (R-PERF-4), by the full path <paramref name="executables"/>
    /// finds in PATH (DECISIONS G4-b). The database is refused when it or a journal
    /// file is a link, and, when <paramref name="checkTracked"/>, when git tracks it or <c>.tenet</c> is a submodule or
    /// nested repository (SPEC.md §5.7: session-start, post-commit and sync only, so edit-time hooks start no git
    /// process). Fails with the config, link or database error; nothing is written then.
    /// </summary>
    public static async Task<Result<RepositoryGraph>> OpenAsync(
        string repoRoot,
        TimeSpan busyTimeout,
        IProcessRunner gitRunner,
        IExecutableLocator executables,
        bool checkTracked,
        CancellationToken cancellationToken)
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

        IClock clock = new SystemClock();
        var opened = await RepositoryDatabase.OpenAsync(repoRoot, busyTimeout, gitRunner, executables, checkTracked, clock, cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return Result<RepositoryGraph>.Failure(opened.Error);
        }

        var connections = opened.Value;
        var git = new GitClient(gitRunner, executables, repoRoot);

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
            config.Value, loggers, session, Sync, new PostCommitCapture(commits), new Parts(repoRoot, connections, redactor.Value, git, gitRunner, executables, clock)));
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
        var (_, connections, redactor, git, _, _, clock) = parts;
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
        var (repoRoot, connections, redactor, git, gitRunner, executables, _) = parts;
        var learning = Config.Learning;
        var files = new GuardedFiles();
        var astGrepRunner = new TimeoutProcessRunner(new SystemProcessRunner(), AstGrepTimeout);
        var engine = new AstGrepCheckEngine(astGrepRunner, astGrep);
        var parser = new CandidateRuleParser();
        var ruleFiles = new YamlRuleFileStore(repoRoot, files);
        var fixValidator = new FixValidator(
            parser, new AstGrepFixApplier(astGrepRunner, astGrep), engine, new RuleConflictChecker(ruleFiles, engine), redactor);
        var generator = new LlmRuleGenerator(
            corrections,
            clusters,
            runner,
            new RuleValidationLadder(parser, engine),
            fixValidator,
            parser,
            redactor,
            loggers.CreateLogger<LlmRuleGenerator>(),
            learning.MaxGenerationAttempts,
            learning.MaxCorrectionLines);
        var backtester = new Backtester(
            git, git, new GitIndex(gitRunner, executables, repoRoot), engine, repoRoot, learning.BacktestCommits, loggers.CreateLogger<Backtester>(), BacktestLimits.Default);
        return new CandidateProposer(
            clusters,
            generator,
            backtester,
            new LlmBacktestJudge(runner, files, repoRoot, redactor),
            new LeaseRenewingRuleCandidateStore(new SqliteRuleCandidateStore(connections), lease),
            ruleFiles,
            lease,
            redactor,
            loggers.CreateLogger<CandidateProposer>());
    }

    /// <summary>
    /// Reads what <c>tenet learn --rule</c> was given (SPEC.md §7.17 step 1; DECISIONS P3-11 j, n): the statement and the
    /// example files, redacted with this repository's patterns and within <c>learning.max_correction_lines</c>.
    /// </summary>
    public Result<WordsRuleRequest> ReadWordsRequest(string statement, string? bad, string? good) =>
        new WordsRuleRequestReader(new GuardedFiles(), parts.Redactor, Config.Learning.MaxCorrectionLines).Read(statement, bad, good);

    /// <summary>
    /// One <c>tenet learn --rule</c> run over <paramref name="clients"/> (SPEC.md §7.17; DECISIONS P3-11, W4-e): the learn
    /// lease, C6, the developer's confirmation in <paramref name="terminal"/> (the edit in <c>$EDITOR</c> through T3.9's
    /// launcher, P3-9), generation with the fix validation of a rule from words, the backtest with C5 labels and the
    /// candidate with origin words. ast-grep from <paramref name="astGrep"/> has the 60 s limit of rule generation in learn.
    /// </summary>
    public WordsRuleService Words(LlmClients clients, AstGrepPaths astGrep, LearnTerminal terminal)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(astGrep);
        ArgumentNullException.ThrowIfNull(terminal);
        var (repoRoot, connections, redactor, git, gitRunner, executables, clock) = parts;
        var learning = Config.Learning;
        var lease = LearnLease.Create(new SqliteLeaseStore(connections), clock);
        var tally = new LlmUsageTally(new SqliteLlmUsageStore(connections));
        var runner = new LlmCallRunner(
            clients, PromptLoader.ForTenet(), new SqliteLlmResultStore(connections), new LeaseRenewingUsageStore(tally, lease), redactor, clock);
        var files = new GuardedFiles();
        var astGrepRunner = new TimeoutProcessRunner(new SystemProcessRunner(), AstGrepTimeout);
        var engine = new AstGrepCheckEngine(astGrepRunner, astGrep);
        var parser = new CandidateRuleParser();
        var fixValidator = new FixValidator(
            parser, new AstGrepFixApplier(astGrepRunner, astGrep), engine, new RuleConflictChecker(new YamlRuleFileStore(repoRoot, files), engine), redactor);
        var confirmation = new TerminalExampleConfirmation(
            terminal.Input,
            terminal.Output,
            new WordsExamplesEditing(
                new ExternalTextEditor(repoRoot, terminal.Variables, executables, terminal.Editor, files, new GuardedDeletions()), new WordsExamplesDocument(), redactor));
        return new WordsRuleService(
            lease,
            new LlmRuleExampleWriter(runner, parser, redactor, learning.MaxCorrectionLines),
            confirmation,
            new LlmWordsRuleGenerator(runner, new RuleValidationLadder(parser, engine), fixValidator, parser, redactor, learning.MaxGenerationAttempts),
            new Backtester(
                git, git, new GitIndex(gitRunner, executables, repoRoot), engine, repoRoot, learning.BacktestCommits, loggers.CreateLogger<Backtester>(), BacktestLimits.Default),
            new LlmBacktestJudge(runner, files, repoRoot, redactor),
            new LeaseRenewingRuleCandidateStore(new SqliteRuleCandidateStore(connections), lease),
            redactor,
            parser,
            tally,
            loggers.CreateLogger<WordsRuleService>(),
            learning.MaxCorrectionLines);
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
    /// <c>user.name</c>, the database, the AGENTS.md block writer, <c>$EDITOR</c> read from <paramref name="variables"/>,
    /// found by the graph's executable locator (DECISIONS G4-b) and run through <paramref name="interactive"/>, and the backtester of an edited rule with the limits of <c>tenet backtest</c>
    /// (each git call and ast-grep run limited to <paramref name="backtestTimeout"/>; P3-9 (v)). No LLM.
    /// </summary>
    public ReviewService Review(
        AstGrepPaths astGrep, TimeSpan astGrepTimeout, TimeSpan backtestTimeout, IEnvironmentVariables variables, IInteractiveProcessRunner interactive)
    {
        var (repoRoot, connections, redactor, git, _, executables, clock) = parts;
        var files = new GuardedFiles();
        var ruleFiles = new YamlRuleFileStore(repoRoot, files);
        var astGrepRunner = new TimeoutProcessRunner(new SystemProcessRunner(), astGrepTimeout);
        var engine = new AstGrepCheckEngine(astGrepRunner, astGrep);
        var parser = new CandidateRuleParser();
        var candidates = new SqliteRuleCandidateStore(connections);
        var materials = new ReviewMaterials(new SqliteCorrectionStore(connections));
        var conflicts = new RuleConflictChecker(ruleFiles, engine);
        var approval = new RuleApproval(
            candidates,
            materials,
            new ApprovalDraft(git, ruleFiles, parser, clock, Config.Rules.InitialMode),
            conflicts,
            new RuleTester(engine, new AstGrepFixApplier(astGrepRunner, astGrep)),
            ruleFiles,
            ruleFiles,
            new ApprovedRulesRefresh(ruleFiles, new SqliteRuleIndex(connections), new AgentsBlockWriter(repoRoot, ruleFiles, files, redactor), redactor),
            redactor);
        var editing = new CandidateEditing(
            candidates,
            materials,
            new ExternalTextEditor(repoRoot, variables, executables, interactive, files, new GuardedDeletions()),
            new CandidateEditDocument(),
            new RuleValidationLadder(parser, engine),
            conflicts,
            EditBacktester(astGrep, backtestTimeout),
            redactor);
        return new ReviewService(candidates, materials, conflicts, approval, editing, redactor);
    }

    /// <summary>
    /// The rule-health listing of <c>tenet review</c> (SPEC.md §7.12; DECISIONS W4-f T4.10): rule health over the
    /// database with the repository's <c>rules</c> settings, the rule files, and the shared mode change of <c>tenet rule mode</c>
    /// over this graph's database (DECISIONS T4.9-a6, T4.10-r2). No LLM.
    /// </summary>
    public RuleHealthReview ReviewHealth()
    {
        var (repoRoot, connections, redactor, _, _, _, clock) = parts;
        var files = new GuardedFiles();
        var ruleFiles = new YamlRuleFileStore(repoRoot, files);
        var store = new SqliteRuleHealthStore(connections);
        return new RuleHealthReview(
            new RuleHealthService(store, Config.Rules, clock),
            store,
            ruleFiles,
            new RuleModeChange(
                ruleFiles,
                new AgentsBlockWriter(repoRoot, ruleFiles, files, redactor),
                _ => Task.FromResult(Result<RuleModeStores?>.Success(new RuleModeStores(store, new SqliteRuleIndex(connections)))),
                redactor));
    }

    // The backtester of `tenet backtest` (SPEC.md §7.6; DECISIONS P3-6 (m)): hardened git and ast-grep, each process with
    // its own time limit, learning.backtest_commits and the default read limits; it makes no LLM call.
    private Backtester EditBacktester(AstGrepPaths astGrep, TimeSpan timeout)
    {
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), timeout);
        var git = new GitClient(runner, parts.Executables, parts.RepoRoot);
        return new Backtester(
            git,
            git,
            new GitIndex(runner, parts.Executables, parts.RepoRoot),
            new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), timeout), astGrep),
            parts.RepoRoot,
            Config.Learning.BacktestCommits,
            loggers.CreateLogger<Backtester>(),
            BacktestLimits.Default);
    }

    /// <summary>
    /// The check of the post-tool-use hook (SPEC.md §3.1, §7.8; DECISIONS W4-d T4.6, W4-f T4.6-2 … T4.6-4): the rule files,
    /// the bundled ast-grep at <paramref name="astGrep"/> (each run limited to <paramref name="astGrepTimeout"/>, and stopped
    /// with the hook), the violations stored with the session's model, and a suppression chain that does not honour a
    /// <c>tenet-ignore</c> comment the edit wrote. The rules a run checked are recorded in <paramref name="touched"/> for
    /// rule health (SPEC.md §7.12). No LLM (R-ARCH-5).
    /// </summary>
    public EditCheck EditCheck(AstGrepPaths astGrep, TimeSpan astGrepTimeout, TouchedRules touched)
    {
        var (repoRoot, connections, redactor, _, _, _, clock) = parts;
        var files = new GuardedFiles();
        var engine = new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), astGrepTimeout), astGrep);
        var logger = loggers.CreateLogger<EditCheck>();
        CheckRunner RunnerFor(ChangedLines edit) => new(
            engine,
            new HitFilterChain([new ChangedLinesFilter(), new EditWrittenSuppressionGuard(new SuppressionFilter(files, redactor), edit)]),
            new SqliteViolationStore(connections),
            new SqliteRuleHealthStore(connections),
            new SessionModelAttributor(),
            files,
            redactor,
            clock,
            logger);
        return new EditCheck(
            repoRoot,
            new YamlRuleFileStore(repoRoot, files),
            new SqliteSessionStore(connections),
            files,
            RunnerFor,
            new FailureMessageRenderer(),
            redactor,
            Config.Checks.ChangedLinesOnly,
            touched,
            logger);
    }

    /// <summary>
    /// Rule health as the last step of a hook call (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.10-1): rule health over the
    /// database with the repository's <c>rules</c> settings, run by <paramref name="steps"/> (at least 200 ms left, not
    /// when the hook's result is a block; DECISIONS T4.6-i). No LLM.
    /// </summary>
    public RuleHealthStep HealthStep(HookStepRunner steps)
    {
        var (_, connections, _, _, _, _, clock) = parts;
        return new RuleHealthStep(
            new RuleHealthService(new SqliteRuleHealthStore(connections), Config.Rules, clock), steps, loggers.CreateLogger<RuleHealthStep>());
    }

    /// <summary>The runner of the steps after a hook's check (SPEC.md §3.3), over <paramref name="timeLeft"/>.</summary>
    public HookStepRunner StepRunner(Func<TimeSpan> timeLeft) => new(timeLeft, loggers.CreateLogger<HookStepRunner>());

    /// <summary>
    /// The check of the git pre-commit hook (SPEC.md §3.1, §7.8, §7.16; DECISIONS W4-d T4.6, W4-f T4.6-1, T4.6-b): the
    /// staged selection of <c>tenet check --staged</c> through the hardened git client (a partly staged file is read from the
    /// index), ast-grep as for <see cref="EditCheck"/>, each violation attributed to the recorded AI edit's model (unknown,
    /// logged, when the database cannot say; DECISIONS T5.1-b), <c>TENET_BYPASS</c> and <c>CLAUDECODE</c> read from
    /// <paramref name="environment"/>, and rule health last (<paramref name="health"/>). No LLM (R-ARCH-5).
    /// </summary>
    public PreCommitCheck PreCommit(AstGrepPaths astGrep, TimeSpan astGrepTimeout, IEnvironmentVariables environment, RuleHealthStep health)
    {
        var (repoRoot, connections, redactor, git, gitRunner, executables, clock) = parts;
        var index = new GitIndex(gitRunner, executables, repoRoot);
        var selector = new CheckTargetSelector(git, git, index, index, repoRoot);
        var changedLinesOnly = Config.Checks.ChangedLinesOnly;
        var files = new GuardedFiles();
        var logger = loggers.CreateLogger<PreCommitCheck>();
        var violations = new SqliteViolationStore(connections);
        var runner = new CheckRunner(
            new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), astGrepTimeout), astGrep),
            CompositionRoot.CreateHitFilterChain(redactor),
            violations,
            new SqliteRuleHealthStore(connections),
            new FallbackModelAttributor(new AiEditLineAttributor(new SqliteAiEditStore(connections)), logger),
            files,
            redactor,
            clock,
            logger);
        return new PreCommitCheck(
            repoRoot,
            new YamlRuleFileStore(repoRoot, files),
            (include, cancellationToken) => selector.SelectAsync(CheckMode.Staged, ci: false, changedLinesOnly, only: null, include, cancellationToken),
            runner,
            violations,
            new FailureMessageRenderer(),
            redactor,
            environment,
            health,
            logger);
    }

    /// <summary>A logger writing to this repository's redacted log (SPEC.md §5.9).</summary>
    public ILogger<T> CreateLogger<T>() => loggers.CreateLogger<T>();

    public void Dispose() => loggers.Dispose();

    // What learn and the learn start are built from.
    private sealed record Parts(
        string RepoRoot, ISqliteConnectionFactory Connections, IRedactor Redactor, GitClient Git, IProcessRunner GitRunner, IExecutableLocator Executables, IClock Clock);
}

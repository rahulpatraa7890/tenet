using System.CommandLine;
using Microsoft.Extensions.Logging;
using Tenet.Agent.Backtests;
using Tenet.Agent.Corrections.NoiseFilters;
using Tenet.Agent.Generation;
using Tenet.Agent.RulePacks;
using Tenet.Checks.AstGrep;
using Tenet.Checks.Conflicts;
using Tenet.Checks.Fixes;
using Tenet.Checks.FailureMessages;
using Tenet.Checks.Health;
using Tenet.Checks.HitFilters;
using Tenet.Checks.RuleFiles;
using Tenet.Checks.RulePacks;
using Tenet.Checks.RuleTests;
using Tenet.Checks.Runs;
using Tenet.Checks.Targets;
using Tenet.Cli.Backtest;
using Tenet.Cli.Check;
using Tenet.Cli.Fix;
using Tenet.Cli.Doctor;
using Tenet.Cli.Init;
using Tenet.Cli.Learn;
using Tenet.Cli.Logging;
using Tenet.Cli.ModeChange;
using Tenet.Cli.Profiles;
using Tenet.Cli.Review;
using Tenet.Cli.RulePacks;
using Tenet.Cli.RuleTest;
using Tenet.Cli.Sync;
using Tenet.Cli.Uninstall;
using Tenet.Cli.Wrong;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Doctor;
using Tenet.Core.Git;
using Tenet.Core.Handoff;
using Tenet.Core.Init;
using Tenet.Core.Logging;
using Tenet.Core.Profiles;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Handoff.AgentsBlock;
using Tenet.Profiles.Attribution;
using Tenet.Profiles.Feedback;
using Tenet.Profiles.Reports;
using Tenet.Profiles.Scorecards;

namespace Tenet.Cli;

/// <summary>Builds the <c>tenet</c> command tree and its object graph (R-PAT-11); the only place that wires objects together.</summary>
internal static class CompositionRoot
{
    private const string Description =
        "Tenet learns a project's rules from AI coding sessions and git history and enforces them on every AI model's edits.";

    // SPEC.md §4: a usage error is 2, and a failure inside Tenet is 3.
    private const int NotInRepositoryExitCode = 1;
    private const int UsageErrorExitCode = 2;
    private const int InternalFailureExitCode = 3;

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    // DECISIONS P3-6 (m): each git call and each ast-grep run of a backtest may take up to 60 s.
    private static readonly TimeSpan BacktestProcessTimeout = TimeSpan.FromSeconds(60);

    // DECISIONS P3-3 (d): each ast-grep run of a CLI verb (R-PERF-4).
    private static readonly TimeSpan AstGrepTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Parses <paramref name="args"/>, runs the verb and returns the exit code; a failure inside Tenet is exit 3.</summary>
    public static int Run(IReadOnlyList<string> args, CliEnvironment environment)
    {
        using var llm = new NetworkLearnLlm(new ProcessEnvironmentVariables());
        return Run(args, environment, llm, new SystemProcessRunner());
    }

    /// <summary>
    /// Runs the CLI with <paramref name="llm"/> as the LLM of <c>tenet learn</c> and <paramref name="starter"/> as what starts
    /// it in the background (tests pass fakes, R-TEST-4).
    /// </summary>
    internal static int Run(IReadOnlyList<string> args, CliEnvironment environment, ILearnLlm llm, IDetachedTenetStarter starter)
    {
        try
        {
            var configuration = new InvocationConfiguration
            {
                Output = environment.Output,
                Error = environment.Error,
                EnableDefaultExceptionHandler = false,
            };
            var parsed = CreateRootCommand(environment, llm, starter).Parse(args);
            var exitCode = parsed.Invoke(configuration);

            // The parser prints the problem and help, but exits 1; SPEC.md §4 makes a usage error 2.
            return parsed.Errors.Count > 0 ? UsageErrorExitCode : exitCode;
        }
        catch (Exception exception)
        {
            // R-CODE-6: the top-level catch of the CLI.
            environment.Error.WriteLine(InternalErrorLine(exception));
            return InternalFailureExitCode;
        }
    }

    /// <summary>
    /// The line printed for a failure inside Tenet. Only the exception's kind is shown, because its text could hold file
    /// content (R-ERR-5); a native SQLite library that cannot be loaded shows its fixed message, which names the library.
    /// </summary>
    internal static string InternalErrorLine(Exception exception) => exception is SqliteLibraryUnavailableException
        ? $"tenet: {exception.Message}."
        : $"tenet: internal error ({exception.GetType().Name}).";

    /// <summary>The command tree, with each verb's graph built when it runs.</summary>
    public static RootCommand CreateRootCommand(CliEnvironment environment, ILearnLlm llm, IDetachedTenetStarter starter)
    {
        var root = new RootCommand(Description);
        root.Subcommands.Add(SyncCommand.Create(new SyncHandler(environment.Output, environment.Error, () => environment.WorkingDirectory, new SyncRunner(environment.ClaudeHome))));
        root.Subcommands.Add(LearnCommand.Create(new LearnHandler(
            environment.Output, environment.Error, () => environment.WorkingDirectory, environment.ConfigFolders, environment.AstGrep, llm, starter,
            new LearnTerminal(() => environment.IsTerminal, environment.Input, environment.Output, environment.Variables, new SystemProcessRunner()))));
        root.Subcommands.Add(InitCommand.Create((noHooks, cancellationToken) => RunInitAsync(environment, noHooks, cancellationToken)));
        root.Subcommands.Add(UninstallCommand.Create((purge, cancellationToken) => RunUninstallAsync(environment, purge, cancellationToken)));
        root.Subcommands.Add(DoctorCommand.Create((format, cancellationToken) => RunDoctorAsync(environment, format, cancellationToken)));
        root.Subcommands.Add(BacktestCommand.Create(new BacktestHandler(
            environment.Output, environment.Error, () => environment.WorkingDirectory, repositoryRoot => OpenBacktest(repositoryRoot, environment.AstGrep))));
        root.Subcommands.Add(ReviewCommand.Create(new ReviewHandler(
            environment.Input,
            environment.Output,
            environment.Error,
            () => environment.WorkingDirectory,
            (repositoryRoot, cancellationToken) => OpenReviewAsync(repositoryRoot, environment, cancellationToken))));
        root.Subcommands.Add(CheckCommand.Create((options, cancellationToken) => new CheckHandler(
            environment.Output,
            environment.Error,
            () => environment.WorkingDirectory,
            CheckRepoConfig,
            (repositoryRoot, ci, token) => OpenCheckAsync(repositoryRoot, ci, environment.AstGrep, token),
            CheckWriters(),
            environment.AstGrep).RunAsync(options, cancellationToken)));
        root.Subcommands.Add(FixCommand.Create((options, cancellationToken) => new FixHandler(
            environment.Output,
            environment.Error,
            () => environment.WorkingDirectory,
            CheckRepoConfig,
            (repositoryRoot, token) => OpenFixAsync(repositoryRoot, environment.AstGrep, token),
            environment.AstGrep).RunAsync(options, cancellationToken)));
        root.Subcommands.Add(WrongCommand.Create((id, reason, cancellationToken) =>
            new WrongHandler(environment.Output, environment.Error, () => environment.WorkingDirectory, OpenWrongAsync, EvaluateHealthAfterWrongAsync)
                .RunAsync(id, reason, cancellationToken)));
        var profiles = new ProfilesHandler(
            environment.Output,
            environment.Error,
            () => environment.WorkingDirectory,
            (repositoryRoot, token) => OpenProfilesAsync(repositoryRoot, new SystemClock(), token),
            (repositoryRoot, token) => OpenScorecardAsync(repositoryRoot, new SystemClock(), token));
        root.Subcommands.Add(ProfilesCommand.Create(profiles.RunAsync, profiles.RunScorecardAsync));
        var rule = new Command("rule", "Work with the approved rules in .tenet/rules.");
        rule.Subcommands.Add(RuleModeCommand.Create((ruleId, mode, cancellationToken) =>
            new RuleModeHandler(environment.Output, environment.Error, () => environment.WorkingDirectory, OpenRuleModeChange).RunAsync(ruleId, mode, cancellationToken)));
        rule.Subcommands.Add(RuleTestCommand.Create((ruleId, cancellationToken) => RunRuleTestAsync(environment, ruleId, cancellationToken)));
        rule.Subcommands.Add(RuleExportCommand.Create((ruleIds, outPath, cancellationToken) => RunRuleExportAsync(environment, ruleIds, outPath, cancellationToken)));
        rule.Subcommands.Add(RuleImportCommand.Create(new RuleImportHandler(
            environment.Output, environment.Error, () => environment.WorkingDirectory,
            (repositoryRoot, cancellationToken) => OpenRuleImportAsync(repositoryRoot, environment.AstGrep, cancellationToken))));
        root.Subcommands.Add(rule);
        return root;
    }

    /// <summary>
    /// The rule tests of the repository at <paramref name="repositoryRoot"/> (SPEC.md §5.4), run with the ast-grep at
    /// <paramref name="astGrep"/>, each run limited to 30 s; a rule's fix is checked too (SPEC.md §7.19 step 3). Reads files
    /// only: fixes are applied to the test cases in memory.
    /// </summary>
    internal static RuleTestSuite CreateRuleTestSuite(string repositoryRoot, AstGrepPaths astGrep)
    {
        var astGrepRunner = new TimeoutProcessRunner(new SystemProcessRunner(), AstGrepTimeout);
        return new(
            new YamlRuleFileStore(repositoryRoot, new GuardedFiles()),
            new RuleTester(new AstGrepCheckEngine(astGrepRunner, astGrep), new AstGrepFixApplier(astGrepRunner, astGrep)));
    }

    /// <summary>
    /// The hit filters of a check run, in SPEC.md §7.8 step 3's order (R-PAT-6): changed lines, then <c>tenet-ignore</c>
    /// suppression, which reads working-tree files through the guard and redacts each reason with <paramref name="redactor"/>.
    /// </summary>
    public static HitFilterChain CreateHitFilterChain(IRedactor redactor) => new(
    [
        new ChangedLinesFilter(),
        new SuppressionFilter(new GuardedFiles(), redactor),
    ]);

    /// <summary>
    /// The noise filters of silent corrections, in SPEC.md §7.2's order (R-PAT-6); <paramref name="maxCorrectionLines"/>
    /// is the repo config's <c>learning.max_correction_lines</c>.
    /// </summary>
    public static NoiseFilterChain CreateNoiseFilterChain(int maxCorrectionLines) => new(
    [
        new IdenticalFilter(),
        new FormattingOnlyFilter(),
        new AiAuthoredFilter(),
        new SizeFilter(maxCorrectionLines),
        new DuplicatePatchFilter(),
    ]);

    /// <summary>The loggers of the CLI and every hook: redacted lines into <c>.tenet/logs/</c> (SPEC.md §5.9, R-ERR-4).</summary>
    public static ILoggerFactory CreateLoggerFactory(string repoRoot, IRedactor redactor, IClock clock)
    {
        var factory = new LoggerFactory([], new LoggerFilterOptions { MinLevel = LogLevel.Information });

        // Added after construction, so disposing the factory disposes the provider and closes the log file.
        factory.AddProvider(new RedactingLoggerProvider(redactor, clock, new LinkRefusingLogSink(repoRoot, new SerilogLogSink(repoRoot))));
        return factory;
    }

    /// <summary>The object graph of <c>tenet init</c> for the repository at <paramref name="repositoryRoot"/>.</summary>
    internal static InitService CreateInitService(string repositoryRoot, ConfigFolders configFolders)
    {
        var files = new GuardedFiles();
        IInitStep[] steps =
        [
            new UserConfigStep(files, UserConfigPath.Resolve(configFolders)),
            new GitignoreStep(files),
            new AgentsBlockStep(config => CreateAgentsBlockWriter(repositoryRoot, config.Redaction.ExtraPatterns)),
            new ClaudeIncludeStep(files),
            new ClaudeCodeHooksStep(files, ClaudeCodeHookEntry.All),
            new GitHooksStep(CreateGitClient(repositoryRoot, Executables()), CreateGitHookSetups(files, new GuardedDeletions())),
        ];
        return new InitService(
            repositoryRoot, new RepoConfigFile(files), new YamlRepoConfig(repositoryRoot), steps, new InstalledRecord(files), new TrustNoticeStep());
    }

    /// <summary>
    /// The AGENTS.md block writer for the repository at <paramref name="repositoryRoot"/> (SPEC.md §5.5): rules from the
    /// rule files, summaries redacted with the built-in kinds and <paramref name="extraPatterns"/> (the repo config's
    /// <c>redaction.extra_patterns</c>); an invalid pattern is the config error.
    /// </summary>
    internal static Result<IAgentsBlockWriter> CreateAgentsBlockWriter(string repositoryRoot, IReadOnlyList<string> extraPatterns)
    {
        var redactor = Redactor.Create(extraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<IAgentsBlockWriter>.Failure(redactor.Error);
        }

        var files = new GuardedFiles();
        return Result<IAgentsBlockWriter>.Success(
            new AgentsBlockWriter(repositoryRoot, new YamlRuleFileStore(repositoryRoot, files), files, redactor.Value));
    }

    /// <summary>The object graph of <c>tenet uninstall</c> for the repository at <paramref name="repositoryRoot"/>.</summary>
    internal static UninstallService CreateUninstallService(string repositoryRoot, bool purge) =>
        CreateUninstallService(repositoryRoot, purge, new Win32ShortNames());

    /// <summary>The object graph of <c>tenet uninstall</c>, with 8.3 short names from <paramref name="shortNames"/> (tests fake them).</summary>
    internal static UninstallService CreateUninstallService(string repositoryRoot, bool purge, IShortNames shortNames)
    {
        var files = new GuardedFiles();
        var deletions = new GuardedDeletions();
        var executables = Executables();
        var committedFiles = new CommittedFileGuard(new GitIndex(GitRunner(), executables, repositoryRoot), shortNames, repositoryRoot);
        IUninstallStep[] steps =
        [
            new ClaudeCodeHooksRemovalStep(files, deletions, ClaudeCodeHookEntry.All),
            new GitHooksRemovalStep(CreateGitClient(repositoryRoot, executables), CreateGitHookSetups(files, deletions)),
            new AgentsBlockRemovalStep(files),
            .. purge ? [new PurgeStep(deletions, committedFiles)] : Array.Empty<IUninstallStep>(),
        ];
        return new UninstallService(repositoryRoot, committedFiles, new InstalledRecord(files), steps);
    }

    /// <summary>
    /// The checks of <c>tenet doctor</c> run in <paramref name="workingDirectory"/> (SPEC.md §7.14), in the order they are
    /// printed. Outside a repository only the checks that need none run. The rule tests run the ast-grep at
    /// <paramref name="astGrep"/>, by default the one beside the running executable.
    /// </summary>
    internal static IReadOnlyList<IDiagnostic> CreateDiagnostics(string workingDirectory, ConfigFolders configFolders, AstGrepPaths? astGrep = null)
    {
        astGrep ??= BundledAstGrep.Beside(AppContext.BaseDirectory);
        var repositoryRoot = RepositoryRootFinder.Find(workingDirectory);

        // `git --version` needs no repository; outside one, git runs in the working folder.
        var executables = Executables();
        var git = CreateGitClient(repositoryRoot ?? Path.GetFullPath(workingDirectory), executables);
        var userConfig = new UserConfigDiagnostic(UserConfigPath.Resolve(configFolders), path => new YamlUserConfig(path));
        if (repositoryRoot is null)
        {
            return [new GitDiagnostic(git), new RepositoryDiagnostic(null), userConfig];
        }

        var files = new GuardedFiles();
        var repoConfig = new YamlRepoConfig(repositoryRoot);
        var databasePath = Path.Combine(repositoryRoot, ".tenet", "tenet.db");
        var connections = new SqliteConnectionFactory(databasePath);
        var database = new DatabaseInspector(databasePath, connections);

        // Run once: the rule-health check reads the database only after this check passed.
        var databaseCheck = new OnceDiagnostic(new DatabaseDiagnostic(
            repositoryRoot,
            new CommittedFileGuard(new GitIndex(GitRunner(), executables, repositoryRoot), new Win32ShortNames(), repositoryRoot),
            database,
            TenetMigrations.CreateReader().Read().Count));
        return
        [
            new GitDiagnostic(git),
            new RepositoryDiagnostic(repositoryRoot),
            new TenetFolderDiagnostic(repositoryRoot),
            userConfig,
            new RepoConfigDiagnostic(repoConfig),
            new ClaudeCodeHooksDiagnostic(repositoryRoot, files, repoConfig, ClaudeCodeHookEntry.All),

            // Inspect only reads; the deletions are there because the setups also serve uninstall.
            new GitHooksDiagnostic(repositoryRoot, git, repoConfig, CreateGitHookSetups(files, new GuardedDeletions())),
            databaseCheck,
            new RuleFilesDiagnostic(new YamlRuleFileStore(repositoryRoot, files)),
            new RuleTestsDiagnostic(CreateRuleTestSuite(repositoryRoot, astGrep), astGrep),
            new RuleHealthDiagnostic(
                databaseCheck,
                databasePath,
                repoConfig,
                rules => new RuleHealthService(new SqliteRuleHealthStore(new ImmutableConnections(connections)), rules, new SystemClock())),
        ];
    }

    /// <summary>
    /// The objects of <c>tenet backtest</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.6; DECISIONS
    /// P3-6): its repo config and log, the rule files, hardened git and the bundled ast-grep, each process with a 60 s limit
    /// (P3-6 (m)). No LLM; the database only for a candidate (P3-6b). <paramref name="astGrep"/> is the ast-grep beside tenet (P3-3 (d)).
    /// </summary>
    internal static Result<BacktestGraph> OpenBacktest(string repositoryRoot, AstGrepPaths astGrep)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<BacktestGraph>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<BacktestGraph>.Failure(redactor.Error);
        }

        var loggers = CreateLoggerFactory(repositoryRoot, redactor.Value, new SystemClock());
        var gitRunner = new TimeoutProcessRunner(new SystemProcessRunner(), BacktestProcessTimeout);
        var executables = Executables();
        var git = new GitClient(gitRunner, executables, repositoryRoot);
        var backtester = new Backtester(
            git,
            git,
            new GitIndex(gitRunner, executables, repositoryRoot),
            new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), BacktestProcessTimeout), astGrep),
            repositoryRoot,
            config.Value.Learning.BacktestCommits,
            loggers.CreateLogger<Backtester>(),
            BacktestLimits.Default);
        var service = new RuleBacktestService(new YamlRuleFileStore(repositoryRoot, new GuardedFiles()), backtester);

        // DECISIONS P3-6b: a candidate's backtest opens the database (checked and migrated like sync and learn) and stores
        // the evidence; a rule's does not open it.
        async Task<Result<CandidateBacktestService>> Candidates(CancellationToken cancellationToken)
        {
            var database = await RepositoryDatabase.OpenAsync(
                repositoryRoot, SqliteConnectionFactory.DefaultBusyTimeout, gitRunner, executables, checkTracked: true, new SystemClock(), cancellationToken)
                .ConfigureAwait(false);
            return database.IsSuccess
                ? Result<CandidateBacktestService>.Success(new CandidateBacktestService(
                    new SqliteRuleCandidateStore(database.Value), new CandidateRuleParser(), backtester, redactor.Value))
                : Result<CandidateBacktestService>.Failure(database.Error);
        }

        return Result<BacktestGraph>.Success(new BacktestGraph(service, Candidates, loggers));
    }

    /// <summary>
    /// The objects of <c>tenet review</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.7; DECISIONS
    /// P3-9): the repository graph (config, database refused when committed, hardened git, log), each git call and each
    /// ast-grep run limited to 30 s (60 s when an edited rule is backtested again, P3-9 (v)), and <c>$EDITOR</c> from the
    /// environment's variables. No LLM (R-SEC-14).
    /// </summary>
    internal static async Task<Result<ReviewGraph>> OpenReviewAsync(string repositoryRoot, CliEnvironment environment, CancellationToken cancellationToken)
    {
        var opened = await RepositoryGraph.OpenAsync(
            repositoryRoot, SqliteConnectionFactory.DefaultBusyTimeout, GitRunner(), Executables(), checkTracked: true, cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return Result<ReviewGraph>.Failure(opened.Error);
        }

        var service = opened.Value.Review(environment.AstGrep, AstGrepTimeout, BacktestProcessTimeout, environment.Variables, new SystemProcessRunner());
        return Result<ReviewGraph>.Success(new ReviewGraph(service, opened.Value.ReviewHealth(), opened.Value));
    }

    /// <summary>
    /// The marking of <c>tenet wrong</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.12; DECISIONS
    /// W4-d T4.9 (1)): its database, refused when it is a link or git tracks it (§5.7), or null when there is none yet,
    /// which is not created. No config, git history, ast-grep or LLM.
    /// </summary>
    internal static async Task<Result<FalseAlarmMarking?>> OpenWrongAsync(string repositoryRoot, CancellationToken cancellationToken)
    {
        var database = await RepositoryDatabase.OpenExistingAsync(repositoryRoot, GitRunner(), Executables(), new SystemClock(), cancellationToken)
            .ConfigureAwait(false);
        if (!database.IsSuccess)
        {
            return Result<FalseAlarmMarking?>.Failure(database.Error);
        }

        return Result<FalseAlarmMarking?>.Success(database.Value is { } connections ? new FalseAlarmMarking(new SqliteViolationStore(connections)) : null);
    }

    /// <summary>
    /// The health evaluation at the end of <c>tenet wrong</c> for the rule <paramref name="ruleId"/> of the repository at
    /// <paramref name="repositoryRoot"/> (SPEC.md §7.12; DECISIONS W4-f T4.9-1, T4.10-r3): the repo config's <c>rules</c>
    /// settings, the rule files and the existing database, opened as <c>tenet wrong</c> opens it and never created. No
    /// git history, ast-grep or LLM.
    /// </summary>
    internal static async Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateHealthAfterWrongAsync(
        string repositoryRoot, string ruleId, CancellationToken cancellationToken)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<IReadOnlyList<RuleDemotionNotice>>.Failure(config.Error);
        }

        var database = await RepositoryDatabase.OpenExistingAsync(repositoryRoot, GitRunner(), Executables(), new SystemClock(), cancellationToken)
            .ConfigureAwait(false);
        if (!database.IsSuccess)
        {
            return Result<IReadOnlyList<RuleDemotionNotice>>.Failure(database.Error);
        }

        if (database.Value is not { } connections)
        {
            return Result<IReadOnlyList<RuleDemotionNotice>>.Success([]);
        }

        var health = new RuleHealthService(new SqliteRuleHealthStore(connections), config.Value.Rules, new SystemClock());
        return await new RuleHealthAfterMark(new YamlRuleFileStore(repositoryRoot, new GuardedFiles()), health)
            .EvaluateAsync(ruleId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The change of <c>tenet rule mode</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §2, §5.5, §7.12;
    /// DECISIONS W4-d T4.9): the rule files, the AGENTS.md block writer with the repo config's redaction, and the database,
    /// opened only after the rule file is written and never created. No rule test, ast-grep or LLM; an invalid config is
    /// the failure.
    /// </summary>
    internal static Result<IRuleModeChange> OpenRuleModeChange(string repositoryRoot)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<IRuleModeChange>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<IRuleModeChange>.Failure(redactor.Error);
        }

        async Task<Result<RuleModeStores?>> OpenDatabaseAsync(CancellationToken cancellationToken)
        {
            var database = await RepositoryDatabase.OpenExistingAsync(repositoryRoot, GitRunner(), Executables(), new SystemClock(), cancellationToken)
                .ConfigureAwait(false);
            if (!database.IsSuccess)
            {
                return Result<RuleModeStores?>.Failure(database.Error);
            }

            return Result<RuleModeStores?>.Success(database.Value is { } connections
                ? new RuleModeStores(new SqliteRuleHealthStore(connections), new SqliteRuleIndex(connections))
                : null);
        }

        var files = new GuardedFiles();
        var ruleFiles = new YamlRuleFileStore(repositoryRoot, files);
        return Result<IRuleModeChange>.Success(
            new RuleModeChange(ruleFiles, new AgentsBlockWriter(repositoryRoot, ruleFiles, files, redactor.Value), OpenDatabaseAsync, redactor.Value));
    }

    /// <summary>
    /// The profile service of <c>tenet profiles</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.9
    /// Details; DECISIONS T5.2-3, T5.2-11): the window from the repo config's <c>rules.health_window_days</c>, and the
    /// database opened as <c>tenet wrong</c> opens it, never created (none is no data), with now from
    /// <paramref name="clock"/>. No rule file, git history, ast-grep or LLM; an invalid config is the failure.
    /// </summary>
    internal static Task<Result<ModelProfileService>> OpenProfilesAsync(string repositoryRoot, IClock clock, CancellationToken cancellationToken) =>
        OpenProfileDataAsync(
            repositoryRoot,
            clock,
            (connections, windowDays) => new ModelProfileService(connections is null ? null : new SqliteModelProfileStore(connections), clock, windowDays),
            cancellationToken);

    /// <summary>
    /// The scorecard service of <c>tenet profiles --scorecard</c> (SPEC.md §7.21; FR-26): the config and database as for
    /// <see cref="OpenProfilesAsync"/>, and the repository's rule files.
    /// </summary>
    internal static Task<Result<ModelScorecardService>> OpenScorecardAsync(string repositoryRoot, IClock clock, CancellationToken cancellationToken) =>
        OpenProfileDataAsync(
            repositoryRoot,
            clock,
            (connections, windowDays) => new ModelScorecardService(
                connections is null
                    ? null
                    : new ScorecardStores(
                        new SqliteModelEditCountStore(connections), new SqliteModelProfileStore(connections), new SqliteRuleHealthStore(connections)),
                new YamlRuleFileStore(repositoryRoot, new GuardedFiles()),
                new ModelScorecard(),
                clock,
                windowDays),
            cancellationToken);

    private static async Task<Result<T>> OpenProfileDataAsync<T>(
        string repositoryRoot, IClock clock, Func<ISqliteConnectionFactory?, int, T> create, CancellationToken cancellationToken)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<T>.Failure(config.Error);
        }

        var database = await RepositoryDatabase.OpenExistingAsync(repositoryRoot, GitRunner(), Executables(), clock, cancellationToken)
            .ConfigureAwait(false);
        return database.IsSuccess
            ? Result<T>.Success(create(database.Value, config.Value.Rules.HealthWindowDays))
            : Result<T>.Failure(database.Error);
    }

    /// <summary>
    /// The repo config of <c>tenet check</c> (SPEC.md §5.2): it loads, and its <c>redaction.extra_patterns</c> are valid; a
    /// failure is a config error (exit 2, DECISIONS W4-d T4.5 (6)).
    /// </summary>
    internal static Result CheckRepoConfig(string repositoryRoot)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        return redactor.IsSuccess ? Result.Success() : Result.Failure(redactor.Error);
    }

    /// <summary>
    /// The objects of <c>tenet check</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.8; DECISIONS
    /// W4-d T4.5, W4-f T4.5-1 … T4.5-3, T5.1-3): its database, opened and migrated, and under <paramref name="ci"/> first
    /// refused when git tracks it or it is a link (§5.7, T4.5-2); the hardened git client; the ast-grep at
    /// <paramref name="astGrep"/>, each run limited to 30 s; the hit filters; the model of each violation from the recorded
    /// AI edits, or <c>unknown</c> in CI; and the rule tests. Any failure here is exit 3. No LLM (R-SEC-14).
    /// </summary>
    internal static async Task<Result<CheckGraph>> OpenCheckAsync(string repositoryRoot, bool ci, AstGrepPaths astGrep, CancellationToken cancellationToken)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<CheckGraph>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<CheckGraph>.Failure(redactor.Error);
        }

        var clock = new SystemClock();
        var gitRunner = GitRunner();
        var executables = Executables();
        var database = await RepositoryDatabase.OpenAsync(
            repositoryRoot, SqliteConnectionFactory.DefaultBusyTimeout, gitRunner, executables, checkTracked: ci, clock, cancellationToken).ConfigureAwait(false);
        if (!database.IsSuccess)
        {
            return Result<CheckGraph>.Failure(database.Error);
        }

        var connections = database.Value;
        var loggers = CreateLoggerFactory(repositoryRoot, redactor.Value, clock);
        var files = new GuardedFiles();
        var git = new GitClient(gitRunner, executables, repositoryRoot);
        var index = new GitIndex(gitRunner, executables, repositoryRoot);
        IModelAttributor attributor = ci ? new UnknownModelAttributor() : new AiEditLineAttributor(new SqliteAiEditStore(connections));
        var runner = new CheckRunner(
            new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), AstGrepTimeout), astGrep),
            CreateHitFilterChain(redactor.Value),
            new SqliteViolationStore(connections),
            new SqliteRuleHealthStore(connections),
            attributor,
            files,
            redactor.Value,
            clock,
            loggers.CreateLogger<CheckRunner>());
        var service = new CheckService(
            new YamlRuleFileStore(repositoryRoot, files),
            new CheckTargetSelector(git, git, index, index, repositoryRoot),
            runner,
            CreateRuleTestSuite(repositoryRoot, astGrep),
            new RuleHealthService(new SqliteRuleHealthStore(connections), config.Value.Rules, clock),
            repositoryRoot,
            config.Value.Checks.ChangedLinesOnly);
        return Result<CheckGraph>.Success(new CheckGraph(service, loggers));
    }

    /// <summary>
    /// The objects of <c>tenet fix</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.19; DECISIONS W4-f
    /// T4.15-3, T4.15-4): its database, opened and migrated, read for local demotions and <c>wrong</c> marks only (hits found
    /// by <c>tenet fix</c> are not stored); the hardened git client for the changed lines; the ast-grep at
    /// <paramref name="astGrep"/>, each run limited to 30 s; the hit filters; and the file writer, which writes only through
    /// <see cref="GuardedFiles"/>. Only this verb builds a <see cref="FileFixer"/>: no hook and no CI run applies a fix.
    /// Any failure here is exit 3. No LLM (R-SEC-14).
    /// </summary>
    internal static async Task<Result<FixGraph>> OpenFixAsync(string repositoryRoot, AstGrepPaths astGrep, CancellationToken cancellationToken)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<FixGraph>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<FixGraph>.Failure(redactor.Error);
        }

        var clock = new SystemClock();
        var gitRunner = GitRunner();
        var executables = Executables();
        var database = await RepositoryDatabase.OpenAsync(
            repositoryRoot, SqliteConnectionFactory.DefaultBusyTimeout, gitRunner, executables, checkTracked: false, clock, cancellationToken).ConfigureAwait(false);
        if (!database.IsSuccess)
        {
            return Result<FixGraph>.Failure(database.Error);
        }

        var connections = database.Value;
        var loggers = CreateLoggerFactory(repositoryRoot, redactor.Value, clock);
        var files = new GuardedFiles();
        var git = new GitClient(gitRunner, executables, repositoryRoot);
        var index = new GitIndex(gitRunner, executables, repositoryRoot);
        var astGrepRunner = new TimeoutProcessRunner(new SystemProcessRunner(), AstGrepTimeout);
        var finder = new FixHitFinder(
            new AstGrepCheckEngine(astGrepRunner, astGrep),
            CreateHitFilterChain(redactor.Value),
            new SqliteRuleHealthStore(connections),
            new SqliteViolationStore(connections),
            files,
            redactor.Value,
            loggers.CreateLogger<FixHitFinder>());
        var service = new FixService(
            new YamlRuleFileStore(repositoryRoot, files),
            new CheckTargetSelector(git, git, index, index, repositoryRoot),
            finder,
            new FileFixer(files, new AstGrepFixApplier(astGrepRunner, astGrep), repositoryRoot),
            repositoryRoot,
            config.Value.Checks.ChangedLinesOnly);
        return Result<FixGraph>.Success(new FixGraph(service, loggers));
    }

    // The output formats of tenet check, picked by --format (R-PAT-3).
    private static Dictionary<CheckFormat, ICheckReportWriter> CheckWriters() => new()
    {
        [CheckFormat.Text] = new CheckTextWriter(new FailureMessageRenderer()),
        [CheckFormat.Json] = new CheckJsonWriter(),
        [CheckFormat.Github] = new CheckGithubWriter(),
    };

    private static GitClient CreateGitClient(string repositoryRoot, IExecutableLocator executables) =>
        new(GitRunner(), executables, repositoryRoot);

    /// <summary>
    /// The objects of <c>tenet rule import</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.20;
    /// DECISIONS P3-13): its repo config and log, the rule files, the pack read through the guard, the bundled ast-grep and
    /// hardened git, each process with a 60 s limit, and the database (checked and migrated like sync and learn). No LLM
    /// client is built, so the import makes no LLM call and opens no network connection (R-SEC-14).
    /// </summary>
    internal static async Task<Result<RuleImportGraph>> OpenRuleImportAsync(string repositoryRoot, AstGrepPaths astGrep, CancellationToken cancellationToken)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<RuleImportGraph>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        if (!redactor.IsSuccess)
        {
            return Result<RuleImportGraph>.Failure(redactor.Error);
        }

        var gitRunner = new TimeoutProcessRunner(new SystemProcessRunner(), BacktestProcessTimeout);
        var executables = Executables();
        var database = await RepositoryDatabase.OpenAsync(
            repositoryRoot, SqliteConnectionFactory.DefaultBusyTimeout, gitRunner, executables, checkTracked: true, new SystemClock(), cancellationToken)
            .ConfigureAwait(false);
        if (!database.IsSuccess)
        {
            return Result<RuleImportGraph>.Failure(database.Error);
        }

        var loggers = CreateLoggerFactory(repositoryRoot, redactor.Value, new SystemClock());
        var git = new GitClient(gitRunner, executables, repositoryRoot);
        var astGrepRunner = new TimeoutProcessRunner(new SystemProcessRunner(), BacktestProcessTimeout);
        var engine = new AstGrepCheckEngine(astGrepRunner, astGrep);
        var ruleFiles = new YamlRuleFileStore(repositoryRoot, new GuardedFiles());
        var parser = new CandidateRuleParser();
        var backtester = new Backtester(
            git,
            git,
            new GitIndex(gitRunner, executables, repositoryRoot),
            engine,
            repositoryRoot,
            config.Value.Learning.BacktestCommits,
            loggers.CreateLogger<Backtester>(),
            BacktestLimits.Default);
        var service = new RulePackImportService(
            new YamlRulePackStore(new GuardedFiles()),
            ruleFiles,
            new SqliteRuleCandidateStore(database.Value),
            new RuleValidationLadder(parser, engine),
            new FixValidator(parser, new AstGrepFixApplier(astGrepRunner, astGrep), engine, new RuleConflictChecker(ruleFiles, engine), redactor.Value),
            backtester,
            redactor.Value);
        return Result<RuleImportGraph>.Success(new RuleImportGraph(service, loggers));
    }

    /// <summary>
    /// The exporter of <c>tenet rule export</c> for the repository at <paramref name="repositoryRoot"/> (SPEC.md §7.20):
    /// its rule files, the pack written through the guard and the repo config's redaction. No database, git or LLM.
    /// </summary>
    internal static Result<RulePackExporter> OpenRuleExport(string repositoryRoot)
    {
        var config = new YamlRepoConfig(repositoryRoot).Load();
        if (!config.IsSuccess)
        {
            return Result<RulePackExporter>.Failure(config.Error);
        }

        var redactor = Redactor.Create(config.Value.Redaction.ExtraPatterns);
        return redactor.IsSuccess
            ? Result<RulePackExporter>.Success(new RulePackExporter(
                new YamlRuleFileStore(repositoryRoot, new GuardedFiles()), new YamlRulePackStore(new GuardedFiles()), redactor.Value, new SystemClock()))
            : Result<RulePackExporter>.Failure(redactor.Error);
    }


    private static TimeoutProcessRunner GitRunner() => new(new SystemProcessRunner(), GitTimeout);

    /// <summary>
    /// Finds git in PATH only, never in the current folder (DECISIONS G4-b). One per object graph: it keeps what it
    /// found, so a graph looks for git once.
    /// </summary>
    internal static PathExecutableLocator Executables() => new(new ProcessEnvironmentVariables());

    // The first setup that applies is used: the managers first, plain .git/hooks last (SPEC.md §7.11).
    private static IGitHookSetup[] CreateGitHookSetups(GuardedFiles files, GuardedDeletions deletions)
    {
        var scripts = new HookScripts(files, deletions);
        var yamlCheck = new YamlHookConfigCheck(files);
        return
        [
            new HuskySetup(scripts),
            new LefthookSetup(files, yamlCheck),
            new PreCommitFrameworkSetup(files, yamlCheck),
            new HooksPathSetup(scripts),
            new GitHooksFolderSetup(scripts),
        ];
    }

    private static Task<int> RunDoctorAsync(CliEnvironment environment, DoctorFormat format, CancellationToken cancellationToken) =>
        new DoctorHandler(new DoctorService(CreateDiagnostics(environment.WorkingDirectory, environment.ConfigFolders, environment.AstGrep)), environment.Output)
            .RunAsync(format, cancellationToken);

    private static Task<int> RunRuleTestAsync(CliEnvironment environment, string? ruleId, CancellationToken cancellationToken) =>
        RunInRepositoryAsync(environment, "rule test", repositoryRoot =>
            new RuleTestHandler(CreateRuleTestSuite(repositoryRoot, environment.AstGrep), environment.AstGrep, environment.Output, environment.Error)
                .RunAsync(ruleId, cancellationToken));

    private static Task<int> RunRuleExportAsync(
        CliEnvironment environment, IReadOnlyList<string> ruleIds, string outPath, CancellationToken cancellationToken) =>
        RunInRepositoryAsync(environment, "rule export", repositoryRoot =>
            new RuleExportHandler(() => OpenRuleExport(repositoryRoot), environment.WorkingDirectory, environment.Output, environment.Error)
                .RunAsync(ruleIds, outPath, cancellationToken));

    private static Task<int> RunInitAsync(CliEnvironment environment, bool noHooks, CancellationToken cancellationToken) =>
        RunInRepositoryAsync(environment, "init", async repositoryRoot =>
        {
            var exitCode = await new InitHandler(CreateInitService(repositoryRoot, environment.ConfigFolders), environment.Output, environment.Error)
                .RunAsync(noHooks, cancellationToken).ConfigureAwait(false);

            // SPEC.md §7.18 step 4: a successful init ends with the day-one offer, which never changes its exit code; a
            // failed init makes no offer (DECISIONS T3.14-4).
            if (exitCode == VerbExitCode.Success)
            {
                await CreateDayOneOffer(environment, repositoryRoot).RunAsync(cancellationToken).ConfigureAwait(false);
            }

            return exitCode;
        });

    // The history import is tenet sync --history in-process, on the repository init set up (DECISIONS W4-f T3.14-1).
    private static DayOneOffer CreateDayOneOffer(CliEnvironment environment, string repositoryRoot)
    {
        var userConfigPath = UserConfigPath.Resolve(environment.ConfigFolders);
        var sync = new SyncRunner(environment.ClaudeHome);
        return new DayOneOffer(
            environment.Input,
            environment.Output,
            environment.Error,
            environment.IsTerminal,
            userConfigPath.IsSuccess ? new YamlUserConfig(userConfigPath.Value) : null,
            cancellationToken => sync.RunAsync(repositoryRoot, history: true, cancellationToken));
    }

    private static Task<int> RunUninstallAsync(CliEnvironment environment, bool purge, CancellationToken cancellationToken) =>
        RunInRepositoryAsync(environment, "uninstall", repositoryRoot =>
            new UninstallHandler(CreateUninstallService(repositoryRoot, purge), environment.Output, environment.Error)
                .RunAsync(cancellationToken));

    // Finds the repository the verb runs in; outside a repository it is exit 1.
    private static async Task<int> RunInRepositoryAsync(CliEnvironment environment, string verb, Func<string, Task<int>> run)
    {
        if (RepositoryRootFinder.Find(environment.WorkingDirectory) is not { } repositoryRoot)
        {
            await environment.Error.WriteLineAsync($"tenet {verb}: refused: this folder is not inside a git repository; run it in your project's folder.")
                .ConfigureAwait(false);
            return NotInRepositoryExitCode;
        }

        return await run(repositoryRoot).ConfigureAwait(false);
    }
}

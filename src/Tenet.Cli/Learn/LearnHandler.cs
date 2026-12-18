using Microsoft.Extensions.Logging;
using Tenet.Agent.Learning;
using Tenet.Agent.Llm;
using Tenet.Checks.AstGrep;
using Tenet.Core.Config;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Learn;

/// <summary>
/// Runs <c>tenet learn [--detach]</c> on the repository of the working directory and maps the outcome to the exit codes
/// of SPEC.md §9 (DECISIONS P2-23, P2-32; R-PAT-5): 0 done, stopped at the call budget, learning off or already running;
/// 1 a failed LLM, git or database step, refused corrections, a lost lease, or a background start that failed; 2 no
/// Tenet repository here or a config error.
/// A run that fails is also logged to the repository's log, since a background run has no output; no user config at all
/// means learning is off (DECISIONS P2-32 (h)).
/// </summary>
internal sealed partial class LearnHandler
{
    // R-PERF-4: every git process of learn has a time limit (DECISIONS P2-32 (g)).
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private static readonly string[] LearnArguments = ["learn"];

    // DECISIONS P3-11 (k): the line of tenet learn --rule until PLAN T3.11b adds the confirmation dialogue.
    private const string RuleNeedsDialogue =
        "tenet: learn --rule needs its confirmation dialogue, which comes with PLAN T3.11b; nothing was sent.";

    private static readonly HashSet<ErrorCode> ConfigErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly ConfigFolders configFolders;
    private readonly AstGrepPaths astGrep;
    private readonly ILearnLlm llm;
    private readonly IDetachedTenetStarter starter;

    public LearnHandler(
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        ConfigFolders configFolders,
        AstGrepPaths astGrep,
        ILearnLlm llm,
        IDetachedTenetStarter starter)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(configFolders);
        ArgumentNullException.ThrowIfNull(astGrep);
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentNullException.ThrowIfNull(starter);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.configFolders = configFolders;
        this.astGrep = astGrep;
        this.llm = llm;
        this.starter = starter;
    }

    public async Task<int> RunAsync(bool detach, CancellationToken cancellationToken)
    {
        if (await FindRepositoryAsync().ConfigureAwait(false) is not { } repoRoot)
        {
            return VerbExitCode.UsageOrConfigError;
        }

        return detach
            ? await StartInBackgroundAsync(repoRoot).ConfigureAwait(false)
            : await LearnAsync(repoRoot, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>tenet learn --rule</c> (SPEC.md §7.17; DECISIONS P3-11 (a), (k), (l)): the repository is found first; the
    /// developer's confirmation dialogue comes with PLAN T3.11b, so until then the run stops here with exit 2, before any
    /// config, database or LLM client is opened.
    /// </summary>
    public async Task<int> RunRuleAsync(CancellationToken cancellationToken)
    {
        if (await FindRepositoryAsync().ConfigureAwait(false) is null)
        {
            return VerbExitCode.UsageOrConfigError;
        }

        await error.WriteLineAsync(RuleNeedsDialogue.AsMemory(), cancellationToken).ConfigureAwait(false);
        return VerbExitCode.UsageOrConfigError;
    }

    private async Task<string?> FindRepositoryAsync()
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is { } repoRoot)
        {
            return repoRoot;
        }

        await error.WriteLineAsync(
            "tenet: no Tenet repository here: run tenet learn inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
        return null;
    }

    private async Task<int> StartInBackgroundAsync(string repoRoot)
    {
        var started = starter.StartDetached(LearnArguments, repoRoot);
        if (!started.IsSuccess)
        {
            return await FailAsync(started.Error).ConfigureAwait(false);
        }

        await output.WriteLineAsync(LearnMessages.StartedInBackground).ConfigureAwait(false);
        return VerbExitCode.Success;
    }

    private async Task<int> LearnAsync(string repoRoot, CancellationToken cancellationToken)
    {
        // DECISIONS P2-32 (c): provider none is checked first, before the database is opened or the lease taken.
        var path = UserConfigPath.Resolve(configFolders);
        var userConfig = path.IsSuccess ? new YamlUserConfig(path.Value).Load() : Result<UserConfig>.Failure(path.Error);
        if (!userConfig.IsSuccess && userConfig.Error.Code != ErrorCode.FileNotFound)
        {
            return await FailAsync(userConfig.Error, LogBeforeTheGraph(repoRoot)).ConfigureAwait(false);
        }

        // DECISIONS P2-32 (h): no user config at all is learning off, like provider none.
        if (!userConfig.IsSuccess || userConfig.Value.Llm.Provider == LlmProvider.None)
        {
            await output.WriteLineAsync(LearnMessages.LearningOff).ConfigureAwait(false);
            return VerbExitCode.Success;
        }

        var llmConfig = userConfig.Value.Llm;
        var opened = await RepositoryGraph.OpenAsync(
                repoRoot, SqliteConnectionFactory.DefaultBusyTimeout, new TimeoutProcessRunner(new SystemProcessRunner(), GitTimeout), CompositionRoot.Executables(), checkTracked: true, cancellationToken)
            .ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await FailAsync(opened.Error, LogBeforeTheGraph(repoRoot)).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var clients = await llm.CreateAsync(llmConfig, new LlmCallBudget(llmConfig.CallBudget), cancellationToken).ConfigureAwait(false);
        if (!clients.IsSuccess)
        {
            return await FailAsync(clients.Error, failure => Failed(graph.CreateLogger<LearnHandler>(), failure.Message)).ConfigureAwait(false);
        }

        var run = await graph.Learn(clients.Value, astGrep).RunAsync(cancellationToken).ConfigureAwait(false);
        return await ReportAsync(run).ConfigureAwait(false);
    }

    // SPEC.md §9 "Run order and output": a run that did not fail prints its summary; every run that took the lease ends
    // with the cost line.
    private async Task<int> ReportAsync(LearnRun run)
    {
        if (run.Outcome == LearnOutcome.AlreadyRunning)
        {
            await output.WriteLineAsync(LearnMessages.AlreadyRunning).ConfigureAwait(false);
            return VerbExitCode.Success;
        }

        var exitCode = VerbExitCode.Success;
        if (run.Failure is { } failure)
        {
            exitCode = await FailAsync(failure).ConfigureAwait(false);
        }
        else
        {
            await output.WriteLineAsync(LearnMessages.Summary(run)).ConfigureAwait(false);
            await output.WriteLineAsync(LearnMessages.Candidates(run)).ConfigureAwait(false);
            if (run.Refused > 0)
            {
                await error.WriteLineAsync(LearnMessages.Refused(run.Refused)).ConfigureAwait(false);
                exitCode = VerbExitCode.NotDone;
            }
        }

        if (run.TookLease)
        {
            await output.WriteLineAsync(LearnMessages.CostLine(run.Usage)).ConfigureAwait(false);
        }

        return exitCode;
    }

    // The failure goes to stderr and, through <paramref name="log"/>, to the repository's log; a run that failed inside
    // LearnService was logged there already.
    private async Task<int> FailAsync(Error failure, Action<Error>? log = null)
    {
        log?.Invoke(failure);
        await error.WriteLineAsync($"tenet: learn failed: {failure.Message.ReplaceLineEndings(" ")}").ConfigureAwait(false);
        return ConfigErrors.Contains(failure.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
    }

    // Before the graph opens there is no repository logger yet: one is made for this line, with the repository's redaction
    // patterns when its config loads, else the built-in ones (SPEC.md §8), and closed again.
    private static Action<Error> LogBeforeTheGraph(string repoRoot) => failure =>
    {
        var config = new YamlRepoConfig(repoRoot).Load();
        var own = config.IsSuccess ? Redactor.Create(config.Value.Redaction.ExtraPatterns) : Redactor.Create([]);
        var redactor = own.IsSuccess ? own.Value : Redactor.Create([]).Value;
        using var loggers = CompositionRoot.CreateLoggerFactory(repoRoot, redactor, new SystemClock());
        Failed(loggers.CreateLogger<LearnHandler>(), failure.Message);
    };

    [LoggerMessage(EventId = 85, Level = LogLevel.Error, Message = "tenet learn failed: {Reason}")]
    private static partial void Failed(ILogger logger, string reason);
}

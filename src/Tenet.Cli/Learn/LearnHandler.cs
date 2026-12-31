using System.Globalization;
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
using Tenet.Core.Text;
using Tenet.Core.Time;

namespace Tenet.Cli.Learn;

/// <summary>
/// Runs <c>tenet learn [--detach]</c> and <c>tenet learn --rule</c> (SPEC.md §7.17) on the repository of the working
/// directory and maps the outcome to the exit codes of SPEC.md §9 and §7.17 (DECISIONS P2-23, P2-32; R-PAT-5): 0 done, stopped at the call budget, learning off or already running;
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

    // SPEC.md §7.17 step 1: the developer must confirm the examples, so --rule needs an interactive terminal.
    private const string RuleNeedsTerminal =
        "tenet: learn --rule needs an interactive terminal, because you confirm the examples there; nothing was sent.";

    private static readonly HashSet<ErrorCode> ConfigErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly ConfigFolders configFolders;
    private readonly AstGrepPaths astGrep;
    private readonly ILearnLlm llm;
    private readonly IDetachedTenetStarter starter;
    private readonly LearnTerminal terminal;

    public LearnHandler(
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        ConfigFolders configFolders,
        AstGrepPaths astGrep,
        ILearnLlm llm,
        IDetachedTenetStarter starter,
        LearnTerminal terminal)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(configFolders);
        ArgumentNullException.ThrowIfNull(astGrep);
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentNullException.ThrowIfNull(starter);
        ArgumentNullException.ThrowIfNull(terminal);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.configFolders = configFolders;
        this.astGrep = astGrep;
        this.llm = llm;
        this.starter = starter;
        this.terminal = terminal;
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
    /// <c>tenet learn --rule</c> (SPEC.md §7.17; DECISIONS P3-11 (l), (m), (n)): the repository is found; the confirmation
    /// needs an interactive terminal (exit 2 otherwise, before anything is opened or sent); <c>provider: none</c> is learning
    /// off; the repository is opened and the arguments read (a refused argument is exit 2); then the run takes the lease,
    /// calls C6, asks for the confirmation, generates, backtests and stores, and its outcome is printed.
    /// </summary>
    public async Task<int> RunRuleAsync(string statement, string? bad, string? good, CancellationToken cancellationToken)
    {
        if (await FindRepositoryAsync().ConfigureAwait(false) is not { } repoRoot)
        {
            return VerbExitCode.UsageOrConfigError;
        }

        if (!terminal.IsInteractive())
        {
            await error.WriteLineAsync(RuleNeedsTerminal.AsMemory(), cancellationToken).ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var llmConfig = await LlmConfigAsync(repoRoot).ConfigureAwait(false);
        if (llmConfig.ExitCode is { } stopped)
        {
            return stopped;
        }

        var opened = await OpenAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await FailAsync(opened.Error, LogBeforeTheGraph(repoRoot)).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var request = graph.ReadWordsRequest(statement, bad, good);
        if (!request.IsSuccess)
        {
            await error.WriteLineAsync($"tenet: learn --rule: {TerminalText.Escape(request.Error.Message.ReplaceLineEndings(" "))}").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var clients = await llm.CreateAsync(llmConfig.Config!, new LlmCallBudget(llmConfig.Config!.CallBudget), cancellationToken).ConfigureAwait(false);
        if (!clients.IsSuccess)
        {
            return await FailAsync(clients.Error, failure => Failed(graph.CreateLogger<LearnHandler>(), failure.Message)).ConfigureAwait(false);
        }

        var run = await graph.Words(clients.Value, astGrep, terminal).RunAsync(request.Value, cancellationToken).ConfigureAwait(false);
        return await ReportAsync(run).ConfigureAwait(false);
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
        var llmConfig = await LlmConfigAsync(repoRoot).ConfigureAwait(false);
        if (llmConfig.ExitCode is { } stopped)
        {
            return stopped;
        }

        var opened = await OpenAsync(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await FailAsync(opened.Error, LogBeforeTheGraph(repoRoot)).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var clients = await llm.CreateAsync(llmConfig.Config!, new LlmCallBudget(llmConfig.Config!.CallBudget), cancellationToken).ConfigureAwait(false);
        if (!clients.IsSuccess)
        {
            return await FailAsync(clients.Error, failure => Failed(graph.CreateLogger<LearnHandler>(), failure.Message)).ConfigureAwait(false);
        }

        var run = await graph.Learn(clients.Value, astGrep).RunAsync(cancellationToken).ConfigureAwait(false);
        return await ReportAsync(run).ConfigureAwait(false);
    }

    // DECISIONS P2-32 (c), (h): provider none is checked first, before the database is opened or the lease taken; no user
    // config at all is learning off, like provider none. The exit code is set when the run stops here.
    private async Task<(LlmConfig? Config, int? ExitCode)> LlmConfigAsync(string repoRoot)
    {
        var path = UserConfigPath.Resolve(configFolders);
        var userConfig = path.IsSuccess ? new YamlUserConfig(path.Value).Load() : Result<UserConfig>.Failure(path.Error);
        if (!userConfig.IsSuccess && userConfig.Error.Code != ErrorCode.FileNotFound)
        {
            return (null, await FailAsync(userConfig.Error, LogBeforeTheGraph(repoRoot)).ConfigureAwait(false));
        }

        if (!userConfig.IsSuccess || userConfig.Value.Llm.Provider == LlmProvider.None)
        {
            await output.WriteLineAsync(LearnMessages.LearningOff).ConfigureAwait(false);
            return (null, VerbExitCode.Success);
        }

        return (userConfig.Value.Llm, null);
    }

    private static Task<Result<RepositoryGraph>> OpenAsync(string repoRoot, CancellationToken cancellationToken) =>
        RepositoryGraph.OpenAsync(
            repoRoot,
            SqliteConnectionFactory.DefaultBusyTimeout,
            new TimeoutProcessRunner(new SystemProcessRunner(), GitTimeout),
            CompositionRoot.Executables(),
            checkTracked: true,
            cancellationToken);

    // SPEC.md §7.17, DECISIONS P3-11 (m): every outcome's line, then the cost line of a run that took the lease. Text from
    // the model is escaped for the terminal.
    private async Task<int> ReportAsync(WordsRuleRun run)
    {
        var exitCode = VerbExitCode.Success;
        if (run.Outcome == WordsRuleOutcome.Failed)
        {
            exitCode = await FailAsync(run.Failure!).ConfigureAwait(false);
        }
        else if (run.Outcome == WordsRuleOutcome.NotExpressible)
        {
            await error.WriteLineAsync(
                $"tenet: learn --rule: no check could be written for this rule ({TerminalText.Escape(run.Reason ?? string.Empty)}); nothing stored.").ConfigureAwait(false);
            exitCode = VerbExitCode.NotDone;
        }
        else
        {
            await output.WriteLineAsync(run.Outcome switch
            {
                WordsRuleOutcome.Stored => string.Create(
                    CultureInfo.InvariantCulture,
                    $"tenet: learn --rule: candidate {run.CandidateId} ({TerminalText.Escape(run.RuleId!)}) stored; review it with tenet review."),
                WordsRuleOutcome.Cancelled => "tenet: learn --rule: cancelled; nothing stored.",
                WordsRuleOutcome.BudgetUsedUp => "tenet: learn --rule: the LLM call budget was used up; nothing stored.",
                _ => LearnMessages.AlreadyRunning,
            }).ConfigureAwait(false);
        }

        if (run.TookLease)
        {
            await output.WriteLineAsync(LearnMessages.CostLine(run.Usage)).ConfigureAwait(false);
        }

        return exitCode;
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

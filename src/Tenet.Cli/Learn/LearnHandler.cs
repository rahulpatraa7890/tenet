using Tenet.Agent.Learning;
using Tenet.Agent.Llm;
using Tenet.Core.Config;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Learn;

/// <summary>
/// Runs <c>tenet learn [--detach]</c> on the repository of the working directory and maps the outcome to the exit codes
/// of SPEC.md §9 (DECISIONS P2-23, P2-32; R-PAT-5): 0 done, stopped at the call budget, learning off or already running;
/// 1 a failed LLM, git or database step, refused corrections, a lost lease, or a background start that failed; 2 no
/// Tenet repository here or a config error.
/// </summary>
internal sealed class LearnHandler
{
    // R-PERF-4: every git process of learn has a time limit (DECISIONS P2-32 (g)).
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private static readonly string[] LearnArguments = ["learn"];

    private static readonly HashSet<ErrorCode> ConfigErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly ConfigFolders configFolders;
    private readonly ILearnLlm llm;
    private readonly IDetachedTenetStarter starter;

    public LearnHandler(
        TextWriter output, TextWriter error, Func<string> workingDirectory, ConfigFolders configFolders, ILearnLlm llm, IDetachedTenetStarter starter)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(configFolders);
        ArgumentNullException.ThrowIfNull(llm);
        ArgumentNullException.ThrowIfNull(starter);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.configFolders = configFolders;
        this.llm = llm;
        this.starter = starter;
    }

    public async Task<int> RunAsync(bool detach, CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet learn inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        return detach
            ? await StartInBackgroundAsync(repoRoot).ConfigureAwait(false)
            : await LearnAsync(repoRoot, cancellationToken).ConfigureAwait(false);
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
        if (!userConfig.IsSuccess)
        {
            return await FailAsync(userConfig.Error).ConfigureAwait(false);
        }

        var llmConfig = userConfig.Value.Llm;
        if (llmConfig.Provider == LlmProvider.None)
        {
            await output.WriteLineAsync(LearnMessages.LearningOff).ConfigureAwait(false);
            return VerbExitCode.Success;
        }

        var opened = await RepositoryGraph.OpenAsync(
                repoRoot, SqliteConnectionFactory.DefaultBusyTimeout, new TimeoutProcessRunner(new SystemProcessRunner(), GitTimeout), checkTracked: true, cancellationToken)
            .ConfigureAwait(false);
        if (!opened.IsSuccess)
        {
            return await FailAsync(opened.Error).ConfigureAwait(false);
        }

        using var graph = opened.Value;
        var clients = await llm.CreateAsync(llmConfig, new LlmCallBudget(llmConfig.CallBudget), cancellationToken).ConfigureAwait(false);
        if (!clients.IsSuccess)
        {
            return await FailAsync(clients.Error).ConfigureAwait(false);
        }

        var run = await graph.Learn(clients.Value).RunAsync(cancellationToken).ConfigureAwait(false);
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

    private async Task<int> FailAsync(Error failure)
    {
        await error.WriteLineAsync($"tenet: learn failed: {failure.Message.ReplaceLineEndings(" ")}").ConfigureAwait(false);
        return ConfigErrors.Contains(failure.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
    }
}

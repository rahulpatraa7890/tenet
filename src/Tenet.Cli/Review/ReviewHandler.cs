using Tenet.Agent.Review;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.Review;

/// <summary>
/// Runs <c>tenet review</c> on the repository of the working directory and maps the outcome to the exit codes of SPEC.md
/// §7.7 (DECISIONS P3-9 (h), (r); R-PAT-5): 0 when the session ends normally, also when approvals were refused or no
/// candidate is waiting; 1 for a failure that stopped the session (the database or git); 2 for no <c>.tenet/</c> or an
/// invalid config; 3 for a check engine failure. Makes no LLM call and opens no network connection (R-SEC-14).
/// </summary>
internal sealed class ReviewHandler
{
    private static readonly HashSet<ErrorCode> SetupErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextReader input;
    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, CancellationToken, Task<Result<ReviewGraph>>> open;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the review's
    /// objects for a repository root, or fails with its config or database error.
    /// </summary>
    public ReviewHandler(
        TextReader input, TextWriter output, TextWriter error, Func<string> workingDirectory, Func<string, CancellationToken, Task<Result<ReviewGraph>>> open)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        this.input = input;
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet review inside a git repository that has a .tenet folder (tenet init).").ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var graph = await open(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!graph.IsSuccess)
        {
            return await FailAsync(graph.Error, SetupErrors.Contains(graph.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone)
                .ConfigureAwait(false);
        }

        using var opened = graph.Value;
        var run = await RunPromptsAsync(opened, cancellationToken).ConfigureAwait(false);
        if (run.IsSuccess)
        {
            return VerbExitCode.Success;
        }

        return await FailAsync(run.Error, run.Error.Code == ErrorCode.CheckEngineFailed ? VerbExitCode.InternalFailure : VerbExitCode.NotDone)
            .ConfigureAwait(false);
    }

    // The rule-health listing first, also when no candidate is waiting, then the candidates unless the developer quit
    // (SPEC.md §7.12 step 2; DECISIONS W4-f T4.10-5).
    private async Task<Result> RunPromptsAsync(ReviewGraph opened, CancellationToken cancellationToken)
    {
        var health = await new RuleHealthPrompt(opened.Health, input, output).RunAsync(cancellationToken).ConfigureAwait(false);
        if (!health.IsSuccess)
        {
            return Result.Failure(health.Error);
        }

        return health.Value
            ? Result.Success()
            : await new ReviewPrompt(opened.Service, input, output).RunAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> FailAsync(Error failure, int exitCode)
    {
        await error.WriteLineAsync($"tenet: review stopped: {TerminalText.Escape(failure.Message)}").ConfigureAwait(false);
        return exitCode;
    }
}

/// <summary>The review's service, its rule-health listing and the log it writes to; disposing it closes the log.</summary>
internal sealed class ReviewGraph(ReviewService service, RuleHealthReview health, IDisposable log) : IDisposable
{
    public ReviewService Service { get; } = service;

    public RuleHealthReview Health { get; } = health;

    public void Dispose() => log.Dispose();
}

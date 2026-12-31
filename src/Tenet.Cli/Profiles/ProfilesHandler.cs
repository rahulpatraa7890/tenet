using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;
using Tenet.Profiles.Reports;
using Tenet.Profiles.Scorecards;

namespace Tenet.Cli.Profiles;

/// <summary>
/// Runs <c>tenet profiles</c> (SPEC.md §2, §4, §7.9 Details; FR-13; DECISIONS T5.2-4, T5.2-9 … T5.2-11) and its
/// <c>--scorecard</c> (§7.21; FR-26) on the repository of the working directory and prints the report as text or
/// JSON version 1. Exit 0 with the report or no data; 1 for a busy database or another database failure; 2 for
/// <c>--model unknown</c>, an empty or blank <c>--model</c>, no <c>.tenet/</c>, an invalid config or a database setup
/// refusal (tracked, linked, nested or newer).
/// </summary>
internal sealed class ProfilesHandler
{
    private static readonly HashSet<ErrorCode> SetupErrors = [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, CancellationToken, Task<Result<ModelProfileService>>> open;
    private readonly Func<string, CancellationToken, Task<Result<ModelScorecardService>>> openScorecard;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the profile
    /// service and <paramref name="openScorecard"/> the scorecard service for a repository root, or each fails with the
    /// config or database error.
    /// </summary>
    public ProfilesHandler(
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        Func<string, CancellationToken, Task<Result<ModelProfileService>>> open,
        Func<string, CancellationToken, Task<Result<ModelScorecardService>>> openScorecard)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(openScorecard);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
        this.openScorecard = openScorecard;
    }

    public async Task<int> RunAsync(string? model, ProfilesFormat format, CancellationToken cancellationToken)
    {
        if (model is not null && string.IsNullOrWhiteSpace(model))
        {
            return await FailAsync("--model needs a model name.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        if (string.Equals(model, ModelName.Unknown, StringComparison.Ordinal))
        {
            return await FailAsync("--model unknown is refused: violations whose model is unknown are not in profiles.", VerbExitCode.UsageOrConfigError)
                .ConfigureAwait(false);
        }

        return await ReportAsync(
            open,
            (service, token) => service.ReportAsync(model, token),
            report => PrintAsync(format == ProfilesFormat.Json
                ? [JsonSerializer.Serialize(ProfilesReportJson.From(report), ProfilesJsonContext.Default.ProfilesReportJson)]
                : ProfilesText.Lines(report, model)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs <c>--scorecard</c>: exit codes as above, and 2 when <c>--model</c> is given too (DECISIONS T5.6-a7). A rule file
    /// that does not load is a notice on stderr and changes no exit code (T5.6-a8).
    /// </summary>
    public async Task<int> RunScorecardAsync(string? model, ProfilesFormat format, CancellationToken cancellationToken)
    {
        if (model is not null)
        {
            return await FailAsync("--model cannot be used with --scorecard.", VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        return await ReportAsync(
            openScorecard,
            (service, token) => service.ReportAsync(token),
            async report =>
            {
                foreach (var failure in report.RuleFileFailures)
                {
                    await error.WriteLineAsync("tenet: rule file not loaded: " + TerminalText.Escape(failure.Error.Message)).ConfigureAwait(false);
                }

                await PrintAsync(format == ProfilesFormat.Json
                    ? [ScorecardReportJson.Serialize(report.Scorecard)]
                    : ScorecardText.Lines(report.Scorecard)).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    // The steps both reports share: the repository, the service, the report, and an exit code for each failure.
    private async Task<int> ReportAsync<TService, TReport>(
        Func<string, CancellationToken, Task<Result<TService>>> openService,
        Func<TService, CancellationToken, Task<Result<TReport>>> read,
        Func<TReport, Task> print,
        CancellationToken cancellationToken)
    {
        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            return await FailAsync("no .tenet/ folder here: run tenet init in your project's folder first.", VerbExitCode.UsageOrConfigError)
                .ConfigureAwait(false);
        }

        var service = await openService(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!service.IsSuccess)
        {
            return await FailAsync(
                TerminalText.Escape(service.Error.Message),
                SetupErrors.Contains(service.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone).ConfigureAwait(false);
        }

        var report = await read(service.Value, cancellationToken).ConfigureAwait(false);
        if (!report.IsSuccess)
        {
            return await FailAsync(TerminalText.Escape(report.Error.Message), VerbExitCode.NotDone).ConfigureAwait(false);
        }

        await print(report.Value).ConfigureAwait(false);
        return VerbExitCode.Success;
    }

    private async Task PrintAsync(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }
    }

    private async Task<int> FailAsync(string message, int exitCode)
    {
        await error.WriteLineAsync("tenet profiles: " + message).ConfigureAwait(false);
        return exitCode;
    }
}

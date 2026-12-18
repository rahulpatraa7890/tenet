using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;
using Tenet.Profiles.Reports;

namespace Tenet.Cli.Profiles;

/// <summary>
/// Runs <c>tenet profiles</c> (SPEC.md §2, §4, §7.9 Details; FR-13; DECISIONS W4-f T5.2-4, T5.2-9 … T5.2-11) on the
/// repository of the working directory and prints the report as text or JSON version 1. Exit 0 with the report or no
/// data; 1 for a busy database or another database failure; 2 for <c>--model unknown</c>, an empty or blank
/// <c>--model</c>, no <c>.tenet/</c>, an invalid config or a database setup refusal (tracked, linked, nested or newer).
/// </summary>
internal sealed class ProfilesHandler
{
    private static readonly HashSet<ErrorCode> SetupErrors = [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, CancellationToken, Task<Result<ModelProfileService>>> open;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the profile
    /// service for a repository root, or fails with the config or database error.
    /// </summary>
    public ProfilesHandler(
        TextWriter output, TextWriter error, Func<string> workingDirectory, Func<string, CancellationToken, Task<Result<ModelProfileService>>> open)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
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

        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            return await FailAsync("no .tenet/ folder here: run tenet init in your project's folder first.", VerbExitCode.UsageOrConfigError)
                .ConfigureAwait(false);
        }

        var service = await open(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!service.IsSuccess)
        {
            return await FailAsync(
                TerminalText.Escape(service.Error.Message),
                SetupErrors.Contains(service.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone).ConfigureAwait(false);
        }

        var report = await service.Value.ReportAsync(model, cancellationToken).ConfigureAwait(false);
        if (!report.IsSuccess)
        {
            return await FailAsync(TerminalText.Escape(report.Error.Message), VerbExitCode.NotDone).ConfigureAwait(false);
        }

        if (format == ProfilesFormat.Json)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(ProfilesReportJson.From(report.Value), ProfilesJsonContext.Default.ProfilesReportJson))
                .ConfigureAwait(false);
        }
        else
        {
            foreach (var line in ProfilesText.Lines(report.Value, model))
            {
                await output.WriteLineAsync(line).ConfigureAwait(false);
            }
        }

        return VerbExitCode.Success;
    }

    private async Task<int> FailAsync(string message, int exitCode)
    {
        await error.WriteLineAsync("tenet profiles: " + message).ConfigureAwait(false);
        return exitCode;
    }
}

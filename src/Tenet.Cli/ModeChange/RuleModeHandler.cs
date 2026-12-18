using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.ModeChange;

/// <summary>
/// Runs <c>tenet rule mode</c> (SPEC.md §2, §4, §5.5, §7.12; FR-17; DECISIONS W4-d T4.9 (2)-(4)) on the repository of the
/// working directory. Exit 0 when the mode was set, with a note for each later step, or was already that mode (with a note when a local
/// demotion still lowers it); 1 for an
/// unknown rule id, a rule file that could not be written or a move the lifecycle refuses; 2 for an id that is not a slug, a mode word that is not one
/// of the four, a rule file or rules folder that does not load, or an invalid config.
/// </summary>
internal sealed class RuleModeHandler
{
    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, Result<IRuleModeChange>> open;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the change for
    /// a repository root, or fails with its config error.
    /// </summary>
    public RuleModeHandler(TextWriter output, TextWriter error, Func<string> workingDirectory, Func<string, Result<IRuleModeChange>> open)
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

    public async Task<int> RunAsync(string ruleId, string modeWord, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        ArgumentNullException.ThrowIfNull(modeWord);
        if (!RuleId.IsValid(ruleId))
        {
            return await FailAsync(
                $"'{TerminalText.Escape(ruleId)}' is not a rule id: an id is a slug of lowercase letters, digits and single dashes, at most {RuleId.MaxLength} characters, not only digits.",
                VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        if (RuleModes.Parse(modeWord) is not { } mode)
        {
            return await FailAsync($"the mode must be off, shadow, warn or block, not '{TerminalText.Escape(modeWord)}'.", VerbExitCode.UsageOrConfigError)
                .ConfigureAwait(false);
        }

        if (TenetFolder.FindRepositoryRoot(workingDirectory()) is not { } repoRoot)
        {
            return await UnknownAsync(ruleId).ConfigureAwait(false);
        }

        var change = open(repoRoot);
        if (!change.IsSuccess)
        {
            return await FailAsync(TerminalText.Escape(change.Error.Message), VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }

        var set = await change.Value.SetAsync(ruleId, mode, RuleModeActor.Developer, cancellationToken).ConfigureAwait(false);
        if (!set.IsSuccess)
        {
            return await FailAsync("the rule file was not changed: " + TerminalText.Escape(set.Error.Message), VerbExitCode.NotDone).ConfigureAwait(false);
        }

        var report = set.Value;
        switch (report.Outcome)
        {
            case RuleModeChangeOutcome.Changed:
                await output.WriteLineAsync($"tenet: {ruleId} mode set to {modeWord}.").ConfigureAwait(false);
                await WriteNotesAsync(report).ConfigureAwait(false);
                return VerbExitCode.Success;
            case RuleModeChangeOutcome.AlreadyInMode:
                await output.WriteLineAsync($"tenet: {ruleId} is already {modeWord}.").ConfigureAwait(false);
                await WriteNotesAsync(report).ConfigureAwait(false);
                return VerbExitCode.Success;
            case RuleModeChangeOutcome.UnknownId:
                return await UnknownAsync(ruleId).ConfigureAwait(false);
            case RuleModeChangeOutcome.NotAllowed:
                return await FailAsync(TerminalText.Escape(report.Problem ?? string.Empty), VerbExitCode.NotDone).ConfigureAwait(false);
            default:
                return await FailAsync(TerminalText.Escape(report.Problem ?? string.Empty), VerbExitCode.UsageOrConfigError).ConfigureAwait(false);
        }
    }

    private async Task WriteNotesAsync(RuleModeChangeReport report)
    {
        foreach (var note in report.Notes)
        {
            await output.WriteLineAsync("tenet rule mode: note: " + TerminalText.Escape(note)).ConfigureAwait(false);
        }
    }

    private Task<int> UnknownAsync(string ruleId) =>
        FailAsync($"unknown rule id {ruleId}: there is no rule file .tenet/rules/{ruleId}.yml.", VerbExitCode.NotDone);

    private async Task<int> FailAsync(string message, int exitCode)
    {
        await error.WriteLineAsync("tenet rule mode: " + message).ConfigureAwait(false);
        return exitCode;
    }
}

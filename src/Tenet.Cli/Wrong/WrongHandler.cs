using System.Globalization;
using Tenet.Core.Checks;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;
using Tenet.Profiles.Feedback;

namespace Tenet.Cli.Wrong;

/// <summary>
/// Runs <c>tenet wrong</c> (SPEC.md §2, §4, §7.12; FR-12; DECISIONS W4-d T4.9 (1)): marks one violation of the
/// repository of the working directory a false alarm. Exit 0 when marked; 1 for an unknown id (also when there is no
/// database yet, which is not created), a violation that cannot be marked (with the reason) or a database failure; 2 for
/// an id that is not a number, a bad <c>--reason</c>, or a config or database setup error.
/// </summary>
internal sealed class WrongHandler
{
    private static readonly Dictionary<string, FalseAlarmReason> Reasons = new(StringComparer.Ordinal)
    {
        ["mismatch"] = FalseAlarmReason.Mismatch,
        ["not-wanted"] = FalseAlarmReason.NotWanted,
    };

    private static readonly HashSet<ErrorCode> SetupErrors = [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.DatabaseNewerThanTenet];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, CancellationToken, Task<Result<FalseAlarmMarking?>>> open;
    private readonly Func<string, string, CancellationToken, Task<Result<IReadOnlyList<RuleDemotionNotice>>>> evaluateHealth;

    /// <summary>
    /// A handler for the working directory <paramref name="workingDirectory"/>; <paramref name="open"/> builds the marking
    /// for a repository root, null when it has no database yet, or fails with the database error.
    /// <paramref name="evaluateHealth"/> evaluates the health of one rule of a repository root after a mark and returns the
    /// demotions it applied (SPEC.md §7.12; DECISIONS W4-f T4.9-1, T4.10-r3).
    /// </summary>
    public WrongHandler(
        TextWriter output,
        TextWriter error,
        Func<string> workingDirectory,
        Func<string, CancellationToken, Task<Result<FalseAlarmMarking?>>> open,
        Func<string, string, CancellationToken, Task<Result<IReadOnlyList<RuleDemotionNotice>>>> evaluateHealth)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(evaluateHealth);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
        this.evaluateHealth = evaluateHealth;
    }

    public async Task<int> RunAsync(string id, string reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(reason);
        if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var violationId))
        {
            return await FailAsync($"'{TerminalText.Escape(id)}' is not a violation id: use the number printed after 'False alarm?'.", VerbExitCode.UsageOrConfigError)
                .ConfigureAwait(false);
        }

        if (!Reasons.TryGetValue(reason, out var falseAlarm))
        {
            return await FailAsync($"--reason must be mismatch or not-wanted, not '{TerminalText.Escape(reason)}'.", VerbExitCode.UsageOrConfigError)
                .ConfigureAwait(false);
        }

        var repoRoot = TenetFolder.FindRepositoryRoot(workingDirectory());
        var marking = repoRoot is not null
            ? await open(repoRoot, cancellationToken).ConfigureAwait(false)
            : Result<FalseAlarmMarking?>.Success(null);
        if (!marking.IsSuccess)
        {
            return await FailAsync(TerminalText.Escape(marking.Error.Message), SetupErrors.Contains(marking.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone)
                .ConfigureAwait(false);
        }

        if (marking.Value is not { } service)
        {
            return await UnknownAsync(violationId).ConfigureAwait(false);
        }

        var marked = await service.MarkAsync(violationId, falseAlarm, cancellationToken).ConfigureAwait(false);
        if (!marked.IsSuccess)
        {
            return await FailAsync(TerminalText.Escape(marked.Error.Message), VerbExitCode.NotDone).ConfigureAwait(false);
        }

        switch (marked.Value.Outcome)
        {
            case FalseAlarmMarkOutcome.Marked:
                await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"tenet: violation {violationId} marked {reason}.")).ConfigureAwait(false);
                await AnnounceDemotionsAsync(repoRoot!, marked.Value.RuleId!, cancellationToken).ConfigureAwait(false);
                return VerbExitCode.Success;
            case FalseAlarmMarkOutcome.UnknownId:
                return await UnknownAsync(violationId).ConfigureAwait(false);
            default:
                return await FailAsync(marked.Value.Refusal + ".", VerbExitCode.NotDone).ConfigureAwait(false);
        }
    }

    // The health of the marked violation's rule is evaluated last (SPEC.md §7.12; DECISIONS W4-f T4.9-1, T4.10-5): a demotion is
    // announced to the developer; a failure is only a note, since the mark stands, and the exit stays 0.
    private async Task AnnounceDemotionsAsync(string repoRoot, string ruleId, CancellationToken cancellationToken)
    {
        var evaluated = await evaluateHealth(repoRoot, ruleId, cancellationToken).ConfigureAwait(false);
        if (!evaluated.IsSuccess)
        {
            await error.WriteLineAsync("tenet wrong: note: rule health was not evaluated: " + TerminalText.Escape(evaluated.Error.Message)).ConfigureAwait(false);
            return;
        }

        foreach (var notice in evaluated.Value)
        {
            await output.WriteLineAsync(notice.Text).ConfigureAwait(false);
        }
    }

    private Task<int> UnknownAsync(long violationId) =>
        FailAsync(string.Create(CultureInfo.InvariantCulture, $"unknown violation id {violationId}."), VerbExitCode.NotDone);

    private async Task<int> FailAsync(string message, int exitCode)
    {
        await error.WriteLineAsync("tenet wrong: " + message).ConfigureAwait(false);
        return exitCode;
    }
}

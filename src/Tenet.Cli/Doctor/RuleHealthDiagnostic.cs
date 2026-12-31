using System.Globalization;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>
/// No rule is demoted locally or in poor health (SPEC.md §7.12, §7.14; DECISIONS W4-f T4.10-5, T1.16-a): one <c>warn</c>
/// naming each such rule, with <c>tenet review</c> as the fix. It reads the database only after the <c>database</c> check
/// passed (that check refuses a linked, committed or in-use database, §5.7), and only through an immutable connection;
/// it never evaluates or demotes, so doctor still writes nothing.
/// </summary>
/// <param name="database">The <c>database</c> check, whose result this one waits for.</param>
/// <param name="databasePath">The database file; with none yet there is no health to report.</param>
/// <param name="repoConfig">The repo config, for the <c>rules</c> settings.</param>
/// <param name="health">Rule health with the given settings, over the database opened immutable.</param>
internal sealed class RuleHealthDiagnostic(
    IDiagnostic database, string databasePath, IRepoConfig repoConfig, Func<RulesConfig, IRuleHealthService> health) : IDiagnostic
{
    private const string FixHint = "Run tenet review to write each local demotion into its rule file, clear it, or see how to change the rule.";

    /// <inheritdoc />
    public string Name => "rule-health";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var databaseResult = await database.RunAsync(cancellationToken).ConfigureAwait(false);
        if (databaseResult.Status != DiagnosticStatus.Ok)
        {
            return DiagnosticResult.Ok("Not checked: the database check did not pass.");
        }

        if (!File.Exists(databasePath))
        {
            return DiagnosticResult.Ok("No rule health yet.");
        }

        var config = repoConfig.Load();
        if (!config.IsSuccess)
        {
            return DiagnosticResult.Ok("Not checked: the repo config does not load (see the repo-config check).");
        }

        var listed = await health(config.Value.Rules).ListAsync(cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess)
        {
            return DiagnosticResult.Warn($"Rule health could not be read: {listed.Error.Message}", "Run `tenet doctor` again in a moment.");
        }

        return listed.Value.Count == 0
            ? DiagnosticResult.Ok("No rule is demoted locally or in poor health.")
            : DiagnosticResult.Warn(string.Join(' ', listed.Value.Select(Describe)), FixHint);
    }

    private static string Describe(RuleHealthReport report)
    {
        var parts = new List<string>();
        if (report.Demotion is { } demotion)
        {
            parts.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"demoted locally to {RuleModes.ToText(demotion.DemotedTo)} (false-alarm rate {demotion.FalseAlarmRate:0.00} over {demotion.Sample} reported)"));
        }

        if (report is { PoorHealth: true, Health: { FalseAlarmRate: { } rate } current })
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"poor health (false-alarm rate {rate:0.00} over {current.Reported} reported)"));
        }

        return $"Rule {report.RuleId}: {string.Join(", ", parts)}.";
    }
}

using System.CommandLine;

namespace Tenet.Cli.Backtest;

/// <summary>
/// <c>tenet backtest &lt;candidate-id | rule-id&gt;</c> (SPEC.md §2, §7.6; R-PAT-5): re-runs the backtest of an approved rule
/// or a proposed candidate (only digits; its evidence is stored) and prints catches and hits (DECISIONS P3-6, P3-6b).
/// </summary>
internal static class BacktestCommand
{
    public const string Name = "backtest";

    public static Command Create(BacktestHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var id = new Argument<string>("candidate-id | rule-id")
        {
            Description = "The id of an approved rule (.tenet/rules/<id>.yml), or of a proposed rule candidate (only digits), whose new evidence is stored.",
        };
        var command = new Command(Name, "Re-run the backtest of a rule or candidate and print its past catches and current hits with commit ids.");
        command.Arguments.Add(id);
        command.SetAction((parseResult, cancellationToken) => handler.RunAsync(parseResult.GetValue(id)!, cancellationToken));
        return command;
    }
}

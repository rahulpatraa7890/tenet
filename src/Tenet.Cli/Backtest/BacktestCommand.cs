using System.CommandLine;

namespace Tenet.Cli.Backtest;

/// <summary>
/// <c>tenet backtest &lt;candidate-id | rule-id&gt;</c> (SPEC.md §2, §7.6; R-PAT-5): re-runs the backtest of an approved rule
/// and prints catches and hits. A candidate id (only digits) comes with PLAN T3.6b (DECISIONS P3-6 (a), (b)).
/// </summary>
internal static class BacktestCommand
{
    public const string Name = "backtest";

    public static Command Create(BacktestHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var id = new Argument<string>("candidate-id | rule-id")
        {
            Description = "The id of an approved rule (.tenet/rules/<id>.yml). Candidate ids (only digits) are not supported yet.",
        };
        var command = new Command(Name, "Re-run the backtest of a rule and print its past catches and current hits with commit ids.");
        command.Arguments.Add(id);
        command.SetAction((parseResult, cancellationToken) => handler.RunAsync(parseResult.GetValue(id)!, cancellationToken));
        return command;
    }
}

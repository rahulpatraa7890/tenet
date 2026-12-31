using System.CommandLine;

namespace Tenet.Cli.ModeChange;

/// <summary>
/// The <c>tenet rule mode &lt;rule-id&gt; &lt;off|shadow|warn|block&gt;</c> verb (SPEC.md §2; FR-17; R-PAT-5): its arguments
/// only. Both reach the handler as written, so it can report a bad one with exit 2.
/// </summary>
internal static class RuleModeCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the rule id and the mode word as written.</summary>
    public static Command Create(Func<string, string, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var ruleId = new Argument<string>("rule-id") { Description = "The rule, as named in .tenet/rules/<rule-id>.yml." };
        var mode = new Argument<string>("mode") { Description = "off, shadow, warn or block." };
        var command = new Command(
            "mode",
            "Set a rule's mode in its rule file and update the AGENTS.md block; also clears the rule's local demotion. "
            + "Only a developer raises a rule's mode.");
        command.Arguments.Add(ruleId);
        command.Arguments.Add(mode);
        command.SetAction((parseResult, cancellationToken) => run(parseResult.GetRequiredValue(ruleId), parseResult.GetRequiredValue(mode), cancellationToken));
        return command;
    }
}

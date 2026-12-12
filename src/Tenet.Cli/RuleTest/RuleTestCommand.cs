using System.CommandLine;

namespace Tenet.Cli.RuleTest;

/// <summary>The <c>tenet rule test [&lt;rule-id&gt;]</c> verb (SPEC.md §2, §5.4; FR-18; R-PAT-5): its arguments only.</summary>
internal static class RuleTestCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the rule id, or null for every rule.</summary>
    public static Command Create(Func<string?, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var ruleId = new Argument<string?>("rule-id")
        {
            Description = "The rule to test; every rule when left out.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var command = new Command(
            "test",
            "Run the rule test files in .tenet/rules/tests: each rule must hit every invalid case and no valid case. "
            + "Exits 1 when a test fails. Reads only; writes nothing.");
        command.Arguments.Add(ruleId);
        command.SetAction((parseResult, cancellationToken) => run(parseResult.GetValue(ruleId), cancellationToken));
        return command;
    }
}

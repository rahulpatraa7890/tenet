using System.CommandLine;

namespace Tenet.Cli.RulePacks;

/// <summary>
/// The <c>tenet rule export &lt;rule-id&gt;… --out &lt;file&gt;</c> verb (SPEC.md §2, §7.20; FR-25; R-PAT-5): its arguments only.
/// No id or no <c>--out</c> is a usage error (exit 2).
/// </summary>
internal static class RuleExportCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the rule ids and the <c>--out</c> path.</summary>
    public static Command Create(Func<IReadOnlyList<string>, string, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var ruleIds = new Argument<string[]>("rule-id")
        {
            Description = "The approved rules to export, by id.",
            Arity = ArgumentArity.OneOrMore,
        };
        var output = new Option<string>("--out")
        {
            Description = "The rule pack file to write; its name without the extension is the pack name and must be a slug.",
            Required = true,
        };
        var command = new Command(
            "export",
            "Write approved rules and their tests to a rule pack file that another repository can import. Writes nothing else.");
        command.Arguments.Add(ruleIds);
        command.Options.Add(output);
        command.SetAction((parseResult, cancellationToken) =>
            run(parseResult.GetValue(ruleIds)!, parseResult.GetValue(output)!, cancellationToken));
        return command;
    }
}

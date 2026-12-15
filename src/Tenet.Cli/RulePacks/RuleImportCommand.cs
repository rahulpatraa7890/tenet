using System.CommandLine;

namespace Tenet.Cli.RulePacks;

/// <summary>The <c>tenet rule import &lt;file&gt;</c> verb (SPEC.md §2, §7.20; FR-25; R-PAT-5): its arguments only.</summary>
internal static class RuleImportCommand
{
    public static Command Create(RuleImportHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var file = new Argument<string>("file") { Description = "The rule pack file to read." };
        var command = new Command(
            "import",
            "Read a rule pack: each rule that passes the checks becomes a rule candidate to review with tenet review. "
            + "Works offline; no LLM is called.");
        command.Arguments.Add(file);
        command.SetAction((parseResult, cancellationToken) => handler.RunAsync(parseResult.GetValue(file)!, cancellationToken));
        return command;
    }
}

using System.CommandLine;

namespace Tenet.Cli.Wrong;

/// <summary>
/// The <c>tenet wrong &lt;violation-id&gt; --reason mismatch|not-wanted</c> verb (SPEC.md §2; FR-12; R-PAT-5): its
/// arguments only. The id and the reason reach the handler as written, so it can report a bad one with exit 2.
/// </summary>
internal static class WrongCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the id and the reason as written.</summary>
    public static Command Create(Func<string, string, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var id = new Argument<string>("violation-id") { Description = "The violation's number, as printed after 'False alarm?'." };
        var reason = new Option<string>("--reason")
        {
            Description = "mismatch: the pattern matched wrongly; not-wanted: the rule is right but not wanted here.",
            Required = true,
        };
        var command = new Command("wrong", "Mark a violation as a false alarm. Only a developer marks a violation wrong.");
        command.Arguments.Add(id);
        command.Options.Add(reason);
        command.SetAction((parseResult, cancellationToken) => run(parseResult.GetRequiredValue(id), parseResult.GetRequiredValue(reason), cancellationToken));
        return command;
    }
}

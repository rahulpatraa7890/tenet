using System.CommandLine;

namespace Tenet.Cli.Learn;

/// <summary>
/// <c>tenet learn [--detach]</c> (SPEC.md §2; R-PAT-5): finds corrections and clusters them (T2.8: find and cluster
/// only). <c>--rule</c> comes with its own task (§7.17).
/// </summary>
internal static class LearnCommand
{
    public const string Name = "learn";

    public static Command Create(LearnHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var detach = new Option<bool>("--detach")
        {
            Description = "Start tenet learn in the background and return at once; its output goes to .tenet/logs/.",
        };
        var command = new Command(Name, "Find corrections in this repository's AI sessions and commits and cluster them into rule proposals.");
        command.Options.Add(detach);
        command.SetAction((parseResult, cancellationToken) => handler.RunAsync(parseResult.GetValue(detach), cancellationToken));
        return command;
    }
}

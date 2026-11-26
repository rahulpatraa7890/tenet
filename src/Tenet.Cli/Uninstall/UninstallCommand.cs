using System.CommandLine;

namespace Tenet.Cli.Uninstall;

/// <summary>The <c>tenet uninstall [--purge]</c> verb (SPEC.md §2; R-PAT-5): its arguments only.</summary>
internal static class UninstallCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the value of <c>--purge</c>.</summary>
    public static Command Create(Func<bool, CancellationToken, Task<int>> run)
    {
        var purge = new Option<bool>("--purge")
        {
            Description = "Also delete Tenet's database .tenet/tenet.db and its logs .tenet/logs/.",
        };
        var command = new Command(
            "uninstall",
            "Remove what tenet init added to hook configs, git hooks and AGENTS.md. Rule files, the repo config and the user "
            + "config are kept. Safe to run twice.");
        command.Options.Add(purge);
        command.SetAction((parseResult, cancellationToken) => run(parseResult.GetValue(purge), cancellationToken));
        return command;
    }
}

using System.CommandLine;

namespace Tenet.Cli.Init;

/// <summary>The <c>tenet init [--no-hooks]</c> verb (SPEC.md §2; R-PAT-5): its arguments only.</summary>
internal static class InitCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the value of <c>--no-hooks</c>.</summary>
    public static Command Create(Func<bool, CancellationToken, Task<int>> run)
    {
        var noHooks = new Option<bool>("--no-hooks")
        {
            Description = "Do not write Claude Code hooks or git hooks.",
        };
        var command = new Command(
            "init",
            "Set up Tenet in this repository: .tenet/, the repo config, .gitignore entries, the AGENTS.md block, the "
            + "CLAUDE.md include line, Claude Code hooks and git pre-commit and post-commit hooks. Safe to run twice.");
        command.Options.Add(noHooks);
        command.SetAction((parseResult, cancellationToken) => run(parseResult.GetValue(noHooks), cancellationToken));
        return command;
    }
}

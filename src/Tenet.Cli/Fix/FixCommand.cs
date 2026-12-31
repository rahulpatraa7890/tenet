using System.CommandLine;

namespace Tenet.Cli.Fix;

/// <summary>
/// The <c>tenet fix [--files &lt;path&gt;…] [--rule &lt;id&gt;] [--dry-run]</c> verb (SPEC.md §2, §7.19; FR-24; R-PAT-5): its
/// options only.
/// </summary>
internal static class FixCommand
{
    /// <summary>The verb, calling <paramref name="run"/> with the options as written.</summary>
    public static Command Create(Func<FixOptions, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var files = new Option<string[]>("--files")
        {
            Description = "Fix these whole files (paths relative to the current folder, inside the repository) instead of the changed lines.",
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = true,
        };
        var rule = new Option<string>("--rule") { Description = "Apply only this rule's fix." };
        var dryRun = new Option<bool>("--dry-run") { Description = "Print the changes as a diff and write nothing." };
        var command = new Command(
            "fix",
            "Apply the fixes of warn and block rules to the changed lines of the working tree. Exits 1 when a file could not be fixed, 2 for a usage or config error, 3 when the fix could not run.");
        command.Options.Add(files);
        command.Options.Add(rule);
        command.Options.Add(dryRun);
        command.SetAction((parseResult, cancellationToken) => run(
            new FixOptions(
                parseResult.GetResult(files) is null ? null : parseResult.GetValue(files),
                parseResult.GetValue(rule),
                parseResult.GetValue(dryRun)),
            cancellationToken));
        return command;
    }
}

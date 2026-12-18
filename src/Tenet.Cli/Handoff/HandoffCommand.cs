using System.CommandLine;

namespace Tenet.Cli.Handoff;

/// <summary>The <c>tenet handoff</c> verb (SPEC.md §2; FR-14; R-PAT-5): it takes no arguments.</summary>
internal static class HandoffCommand
{
    /// <summary>The verb, calling <paramref name="run"/>.</summary>
    public static Command Create(Func<CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var command = new Command("handoff", "Print the current handoff for the next model, rendered from the database. Writes nothing.");
        command.SetAction((_, cancellationToken) => run(cancellationToken));
        return command;
    }
}

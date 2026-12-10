using System.CommandLine;

namespace Tenet.Cli.Sync;

/// <summary>
/// <c>tenet sync [--history]</c> (SPEC.md §2; R-PAT-5): reads all unread transcript lines and unrecorded commits of this
/// repository; <c>--history</c> also reads its existing Claude Code transcripts and recent commits (§7.18).
/// </summary>
internal static class SyncCommand
{
    public const string Name = "sync";

    public static Command Create(SyncHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var history = new Option<bool>("--history")
        {
            Description = "Also read the existing Claude Code transcripts of this repository and the commits of the last "
                + "learning.history_days days.",
        };
        var command = new Command(Name, "Read all unread transcript lines and unrecorded commits of this repository.");
        command.Options.Add(history);
        command.SetAction((parseResult, cancellationToken) => handler.RunAsync(parseResult.GetValue(history), cancellationToken));
        return command;
    }
}

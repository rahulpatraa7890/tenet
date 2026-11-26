using System.CommandLine;

namespace Tenet.Cli.Sync;

/// <summary>
/// <c>tenet sync</c> (SPEC.md §2; R-PAT-5): reads all unread transcript lines and unrecorded commits of this repository.
/// It has no options yet: <c>--history</c> comes with T2.9.
/// </summary>
internal static class SyncCommand
{
    public const string Name = "sync";

    public static Command Create(SyncHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var command = new Command(Name, "Read all unread transcript lines and unrecorded commits of this repository.");
        command.SetAction((_, cancellationToken) => handler.RunAsync(cancellationToken));
        return command;
    }
}

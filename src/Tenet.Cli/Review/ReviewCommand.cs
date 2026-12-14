using System.CommandLine;

namespace Tenet.Cli.Review;

/// <summary>
/// <c>tenet review</c> (SPEC.md §2, §7.7; R-PAT-5): no arguments. Shows each rule candidate and asks to approve, edit,
/// reject, skip or quit.
/// </summary>
internal static class ReviewCommand
{
    public const string Name = "review";

    public static Command Create(ReviewHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var command = new Command(Name, "Review the rule candidates: approve, edit or reject each one.");
        command.SetAction((_, cancellationToken) => handler.RunAsync(cancellationToken));
        return command;
    }
}

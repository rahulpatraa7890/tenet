using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Learn;

/// <summary>A detached starter that starts nothing: it records each call and returns the planted result.</summary>
internal sealed class RecordingStarter : IDetachedTenetStarter
{
    public List<(IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls { get; } = [];

    public Result Outcome { get; set; } = Result.Success();

    public Exception? Throws { get; set; }

    public Result StartDetached(IReadOnlyList<string> arguments, string workingDirectory)
    {
        Calls.Add((arguments, workingDirectory));
        return Throws is { } exception ? throw exception : Outcome;
    }
}

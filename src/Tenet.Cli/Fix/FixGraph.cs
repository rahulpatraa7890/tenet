using Microsoft.Extensions.Logging;
using Tenet.Checks.Fixes;

namespace Tenet.Cli.Fix;

/// <summary>The objects of one <c>tenet fix</c>: its service and the log it writes to; disposing it closes the log file.</summary>
internal sealed class FixGraph(FixService service, ILoggerFactory loggers) : IDisposable
{
    /// <summary>The fix of the repository.</summary>
    public FixService Service { get; } = service;

    public void Dispose() => loggers.Dispose();
}

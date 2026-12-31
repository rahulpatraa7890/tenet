using Microsoft.Extensions.Logging;
using Tenet.Checks.Runs;

namespace Tenet.Cli.Check;

/// <summary>The objects of one <c>tenet check</c>: its service and the log it writes to; disposing it closes the log file.</summary>
internal sealed class CheckGraph(CheckService service, ILoggerFactory loggers) : IDisposable
{
    /// <summary>The check of the repository.</summary>
    public CheckService Service { get; } = service;

    public void Dispose() => loggers.Dispose();
}

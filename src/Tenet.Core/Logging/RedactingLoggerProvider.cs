using Microsoft.Extensions.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Time;

namespace Tenet.Core.Logging;

/// <summary>Creates loggers that format, redact and hand each line to one <see cref="ILogSink"/> (SPEC.md §5.9).</summary>
public sealed class RedactingLoggerProvider(IRedactor redactor, IClock clock, ILogSink sink) : ILoggerProvider
{
    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new RedactingLogger(redactor, clock, sink);

    /// <summary>Disposes the sink, which this provider owns.</summary>
    public void Dispose() => sink.Dispose();
}

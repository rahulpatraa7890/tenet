using System.Globalization;
using Microsoft.Extensions.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Time;

namespace Tenet.Core.Logging;

/// <summary>
/// Writes "&lt;timestamp&gt; [&lt;LVL&gt;] &lt;message&gt;" for Information and above (SPEC.md §5.9). The whole line,
/// exception included, is redacted before the sink sees it (R-SEC-1, R-ERR-5).
/// </summary>
internal sealed class RedactingLogger(IRedactor redactor, IClock clock, ILogSink sink) : ILogger
{
    private const LogLevel MinimumLevel = LogLevel.Information;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= MinimumLevel && logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var timestamp = clock.UtcNow.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        var message = formatter(state, exception);
        var line = exception is null
            ? $"{timestamp} [{LogLevelLabel.For(logLevel)}] {message}"
            : $"{timestamp} [{LogLevelLabel.For(logLevel)}] {message}{Environment.NewLine}{exception}";
        sink.Write(redactor.Redact(line));
    }
}

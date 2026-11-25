using System.Globalization;
using Microsoft.Extensions.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Time;

namespace Tenet.Core.Logging;

/// <summary>
/// Writes "&lt;timestamp&gt; [&lt;LVL&gt;] &lt;message&gt;" for Information to Critical (SPEC.md §5.9). The message and the
/// exception are redacted before the sink sees them (R-SEC-1, R-ERR-5), and line breaks in the message are escaped so
/// text from a repository cannot forge a line.
/// </summary>
internal sealed class RedactingLogger(IRedactor redactor, IClock clock, ILogSink sink) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Information and <= LogLevel.Critical;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        // R-CODE-6 names this one catch-all: logging never breaks the caller, so a line that cannot be produced or
        // written (a throwing formatter, exception text, redactor or sink) is dropped (SPEC.md §5.9).
        try
        {
            sink.Write(new Redacted<string>(Line(logLevel, formatter(state, exception), exception)));
        }
        catch (Exception)
        {
            // The line is dropped; there is nowhere safe left to report it.
        }
    }

    // Each part is redacted with its real line breaks, because some secret kinds are found by them; the message is
    // escaped only afterwards. The finished line holds only redacted parts and Tenet's own timestamp and label.
    private string Line(LogLevel logLevel, string message, Exception? exception)
    {
        var timestamp = clock.UtcNow.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        var head = $"{timestamp} [{LogLevelLabel.For(logLevel)}] {LineBreaks.Escape(redactor.Redact(message).Value)}";
        return exception is null
            ? head
            : head + Environment.NewLine + redactor.Redact(exception.ToString()).Value;
    }
}

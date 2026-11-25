using Microsoft.Extensions.Logging;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Tests.Storage;

namespace Tenet.Core.Tests.Logging;

// SPEC.md §5.9 and R-CODE-6 (named exception): any failure while producing or writing a line is caught inside the
// logger and that line is dropped; only Information to Critical are written.
public sealed class RedactingLoggerFailureTests
{
    private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 11, 25, 9, 30, 15, TimeSpan.Zero));

    private readonly RecordingLogSink sink = new();

    [Fact]
    public void ExceptionWhoseTextCannotBeProduced_LineIsDropped_AndNothingThrows()
    {
        var logger = new RedactingLoggerProvider(Redactor.Create([]).Value, Clock, sink).CreateLogger("test");

        var thrown = Record.Exception(() => logger.LogError(new UnprintableException(), "failed"));

        Assert.Null(thrown);
        Assert.Empty(sink.Lines);
    }

    [Fact]
    public void RedactorThatThrows_LineIsDropped_AndNothingThrows()
    {
        var logger = new RedactingLoggerProvider(new ThrowingRedactor(), Clock, sink).CreateLogger("test");

        var thrown = Record.Exception(() => logger.LogInformation("hello"));

        Assert.Null(thrown);
        Assert.Empty(sink.Lines);
    }

    [Fact]
    public void SinkThatThrows_DoesNotReachTheCaller()
    {
        var logger = new RedactingLoggerProvider(Redactor.Create([]).Value, Clock, new ThrowingSink()).CreateLogger("test");

        Assert.Null(Record.Exception(() => logger.LogWarning("hello")));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    [InlineData(42)]
    public void OutOfRangeLevel_IsNotEnabled_AndNothingIsWrittenOrThrown(int value)
    {
        var level = (LogLevel)value;
        var logger = new RedactingLoggerProvider(Redactor.Create([]).Value, Clock, sink).CreateLogger("test");

        var thrown = Record.Exception(() => logger.Log(level, "odd level"));

        Assert.False(logger.IsEnabled(level));
        Assert.Null(thrown);
        Assert.Empty(sink.Lines);
    }

    private sealed class UnprintableException : Exception
    {
        public override string ToString() => throw new InvalidOperationException("no text");
    }

    private sealed class ThrowingRedactor : IRedactor
    {
        public Redacted<string> Redact(string text) => throw new InvalidOperationException("redactor broke");
    }

    private sealed class ThrowingSink : ILogSink
    {
        public void Write(Redacted<string> line) => throw new IOException("disk full");

        public void Dispose()
        {
        }
    }
}

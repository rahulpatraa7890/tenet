using Microsoft.Extensions.Logging;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Tests.Storage;
using static Tenet.Core.Tests.Redaction.FakeSecret;

namespace Tenet.Core.Tests.Logging;

// SPEC.md §5.9: every log line is "<timestamp> [<LVL>] <message>", the timestamp UTC "O" from IClock, level
// Information and up, and the whole line redacted before it reaches the sink (R-SEC-1, R-ERR-5).
public sealed class RedactingLoggerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 9, 30, 15, TimeSpan.Zero);

    private readonly RecordingLogSink sink = new();

    [Fact]
    public void Information_IsWrittenAsOneLine_WithUtcRoundTripTimestampAndLevel()
    {
        CreateLogger().LogInformation("captured {Count} events", 3);

        Assert.Equal("2026-11-25T09:30:15.0000000+00:00 [INF] captured 3 events", Assert.Single(sink.Lines));
    }

    [Fact]
    public void Timestamp_IsUtc_EvenWhenTheClockValueCarriesAnOffset()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 11, 25, 15, 0, 15, TimeSpan.FromHours(5.5)));

        CreateLogger(clock).LogInformation("x");

        Assert.StartsWith("2026-11-25T09:30:15.0000000+00:00 ", Assert.Single(sink.Lines));
    }

    [Theory]
    [InlineData(LogLevel.Warning, "WRN")]
    [InlineData(LogLevel.Error, "ERR")]
    [InlineData(LogLevel.Critical, "CRT")]
    public void Level_IsWrittenAsItsLabel(LogLevel level, string label)
    {
        CreateLogger().Log(level, "message");

        Assert.Contains($" [{label}] message", Assert.Single(sink.Lines), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LogLevel.Trace)]
    [InlineData(LogLevel.Debug)]
    [InlineData(LogLevel.None)]
    public void BelowInformation_IsNotWritten(LogLevel level)
    {
        var logger = CreateLogger();

        logger.Log(level, "quiet");

        Assert.False(logger.IsEnabled(level));
        Assert.Empty(sink.Lines);
    }

    [Fact]
    public void FR15_SecretsInMessageAndException_AreRedactedBeforeTheSink()
    {
        var anthropic = "sk-ant-" + "api03-" + Filler(90);
        var github = "ghp_" + Filler(36);
        var aws = "AKIA" + new string('Q', 16);

        CreateLogger().LogError(new InvalidOperationException("call failed with " + aws), "keys {A} and {G}", anthropic, github);

        var line = Assert.Single(sink.Lines);
        Assert.DoesNotContain(anthropic, line, StringComparison.Ordinal);
        Assert.DoesNotContain(github, line, StringComparison.Ordinal);
        Assert.DoesNotContain(aws, line, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:" + RedactionKind.AnthropicKey + "]", line, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:" + RedactionKind.GitHubToken + "]", line, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:" + RedactionKind.AwsKey + "]", line, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), line, StringComparison.Ordinal);
    }

    [Fact]
    public void LineBreaksInTheMessage_AreEscaped_SoRepositoryTextCannotForgeALine()
    {
        CreateLogger().LogInformation("file {Name}", "a.ts\r\n2026-01-01T00:00:00.0000000+00:00 [ERR] forged\nend");

        Assert.Equal(
            @"2026-11-25T09:30:15.0000000+00:00 [INF] file a.ts\r\n2026-01-01T00:00:00.0000000+00:00 [ERR] forged\nend",
            Assert.Single(sink.Lines));
    }

    [Fact]
    public void UnicodeLineSeparatorsInTheMessage_AreEscapedToo()
    {
        CreateLogger().LogInformation("text {Value}", "a\u0085b\u2028c\u2029d");

        Assert.Equal(@"2026-11-25T09:30:15.0000000+00:00 [INF] text a\u0085b\u2028c\u2029d", Assert.Single(sink.Lines));
    }

    [Fact]
    public void ExceptionBlock_KeepsItsLineBreaks()
    {
        CreateLogger().LogError(new InvalidOperationException("boom"), "call failed");

        var line = Assert.Single(sink.Lines);
        Assert.StartsWith(
            "2026-11-25T09:30:15.0000000+00:00 [ERR] call failed" + Environment.NewLine + typeof(InvalidOperationException).FullName + ": boom",
            line,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FR15_SecretThatNeedsItsLineBreak_IsRedactedBeforeTheBreakIsEscaped()
    {
        // An env-style value is recognised at the start of a line, so redaction must see the real line breaks.
        var value = Filler(24);

        CreateLogger().LogInformation("loaded {Text}", "settings:\nDB_PASS=" + value + "\nREGION=eu");

        var line = Assert.Single(sink.Lines);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
        Assert.Contains(@"settings:\nDB_PASS=[REDACTED:" + RedactionKind.EnvValue + @"]\nREGION=eu", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Provider_DisposesTheSinkItOwns()
    {
        var provider = new RedactingLoggerProvider(Redactor.Create([]).Value, new FakeClock(Now), sink);

        provider.Dispose();

        Assert.True(sink.Disposed);
    }

    private ILogger CreateLogger(FakeClock? clock = null) =>
        new RedactingLoggerProvider(Redactor.Create([]).Value, clock ?? new FakeClock(Now), sink).CreateLogger("test");
}

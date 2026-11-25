using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Tenet.Cli.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Logging;

// SPEC.md §5.9 through the real Serilog file sink, in a temp folder (R-TEST-4: never the real home or repo).
public sealed partial class LogFileTests : IDisposable
{
    private const long SizeLimitBytes = 1_048_576;
    private const int RetainedFiles = 7;

    private readonly string repoRoot = Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FixedClock clock = new(new DateTimeOffset(2026, 11, 25, 9, 30, 15, TimeSpan.Zero));

    public LogFileTests() => Directory.CreateDirectory(repoRoot);

    private string LogsFolder => Path.Combine(repoRoot, ".tenet", "logs");

    [Fact]
    public void Line_IsWrittenToTheDailyFileUnderDotTenetLogs_InTheSpecFormat()
    {
        using (var factory = CreateLoggerFactory())
        {
            factory.CreateLogger("test").LogWarning("transcript {Path} missing", "a.jsonl");
        }

        var file = Assert.Single(Directory.GetFiles(LogsFolder));
        Assert.Matches(DailyFileName(), Path.GetFileName(file));
        Assert.Equal(
            "2026-11-25T09:30:15.0000000+00:00 [WRN] transcript a.jsonl missing" + Environment.NewLine,
            ReadShared(file));
    }

    [Fact]
    public void Debug_IsNotWritten()
    {
        using (var factory = CreateLoggerFactory())
        {
            factory.CreateLogger("test").LogDebug("noise");
            factory.CreateLogger("test").LogInformation("kept");
        }

        var text = ReadShared(Assert.Single(Directory.GetFiles(LogsFolder)));
        Assert.DoesNotContain("noise", text, StringComparison.Ordinal);
        Assert.Contains("[INF] kept", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR15_SecretsOfEveryKindLogged_OnlyRedactionMarkersReachTheFile()
    {
        var secrets = new Dictionary<string, string>
        {
            [RedactionKind.AnthropicKey] = "sk-ant-" + "api03-" + Filler(90),
            [RedactionKind.OpenAiKey] = "sk-" + "proj-" + Filler(48),
            [RedactionKind.GoogleKey] = "AIza" + Filler(35),
            [RedactionKind.AwsKey] = "AKIA" + new string('Q', 16),
            [RedactionKind.GitHubToken] = "ghp_" + Filler(36),
            [RedactionKind.Jwt] = "eyJ" + Filler(20) + ".eyJ" + Filler(30) + "." + Filler(43),
        };

        using (var factory = CreateLoggerFactory())
        {
            var logger = factory.CreateLogger("test");
            foreach (var secret in secrets.Values)
            {
                logger.LogInformation("value seen: {Value} end", secret);
            }

            logger.LogError(new InvalidOperationException("request failed for " + secrets[RedactionKind.AnthropicKey]), "LLM call failed");
        }

        var text = ReadShared(Assert.Single(Directory.GetFiles(LogsFolder)));
        foreach (var (kind, secret) in secrets)
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            Assert.Contains($"value seen: [REDACTED:{kind}] end", text, StringComparison.Ordinal);
        }

        Assert.Contains("request failed for [REDACTED:" + RedactionKind.AnthropicKey + "]", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FileOverOneMiB_Rolls_AndAtMostSevenFilesAreKept()
    {
        // One line redacted once and written straight to the sink: rolling is the sink's job, and pushing megabytes
        // through the redactor would only load the machine while the redactor's timing tests run.
        var line = Redactor.Create([]).Value.Redact(new string('x', 50_000));
        var lineLength = line.Value.Length + Environment.NewLine.Length;
        using (var sink = new SerilogLogSink(repoRoot))
        {
            // About 9.5 MiB in total: enough for more than seven parts.
            for (var i = 0; i < 200; i++)
            {
                sink.Write(line);
            }
        }

        var files = Directory.GetFiles(LogsFolder);
        Assert.Equal(RetainedFiles, files.Length);
        Assert.All(files, file =>
        {
            Assert.Matches(DailyFileName(), Path.GetFileName(file));
            // A file rolls once it has reached the limit, so the line that reaches it may end just past it.
            Assert.InRange(new FileInfo(file).Length, 1, SizeLimitBytes + lineLength - 1);
        });
        Assert.Contains(files, file => Path.GetFileName(file).Contains('_', StringComparison.Ordinal));
    }

    [Fact]
    public void TwoLoggerFactoriesOnOneFolder_ShareOneFile_AndKeepEveryLine()
    {
        using (var first = CreateLoggerFactory())
        using (var second = CreateLoggerFactory())
        {
            first.CreateLogger("hook").LogInformation("from the first");
            second.CreateLogger("hook").LogInformation("from the second");
            first.CreateLogger("hook").LogInformation("first again");
        }

        var text = ReadShared(Assert.Single(Directory.GetFiles(LogsFolder)));
        Assert.Contains("from the first", text, StringComparison.Ordinal);
        Assert.Contains("from the second", text, StringComparison.Ordinal);
        Assert.Contains("first again", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LogsFolderCannotBeCreated_LoggingDoesNotThrow()
    {
        // A file where the .tenet folder should be makes every write fail.
        File.WriteAllText(Path.Combine(repoRoot, ".tenet"), "not a folder");

        var exception = Record.Exception(() =>
        {
            using var factory = CreateLoggerFactory();
            factory.CreateLogger("test").LogError("still fine");
        });

        Assert.Null(exception);
    }

    public void Dispose() => Directory.Delete(repoRoot, recursive: true);

    private ILoggerFactory CreateLoggerFactory() =>
        CompositionRoot.CreateLoggerFactory(repoRoot, Redactor.Create([]).Value, clock);

    // The file is opened in shared mode, so the test reads it the same way.
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // Fake secrets are built at run time, so no realistic secret literal sits in the source.
    private static string Filler(int length) =>
        string.Create(length, "Ab3dE5gH7jK9mN1pQ", static (span, alphabet) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = alphabet[i % alphabet.Length];
            }
        });

    [GeneratedRegex(@"^tenet-\d{8}(_\d{3})?\.log$")]
    private static partial Regex DailyFileName();

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; } = now;
    }
}

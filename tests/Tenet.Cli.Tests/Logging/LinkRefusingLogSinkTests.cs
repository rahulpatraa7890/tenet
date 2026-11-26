using Tenet.Cli.Logging;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Tests.Logging;

// SPEC.md §5.9 and R-PERF-1: the link check runs once per sink, so a logs folder crowded with files (a repository
// can commit thousands) cannot make every log line slow enough to eat the 2 s hook budget. The test counts the real
// link checks instead of timing them: a scan per line is 100 checks however fast or slow the machine is.
public sealed class LinkRefusingLogSinkTests : IDisposable
{
    private const int CrowdingFiles = 2_000;
    private const int Lines = 100;

    private readonly string repoRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void CrowdedLogsFolder_LinkCheckRunsOnce_AndEveryLineIsPassedOn()
    {
        var logs = Directory.CreateDirectory(LogFiles.LogsPath(repoRoot)).FullName;
        for (var i = 0; i < CrowdingFiles; i++)
        {
            File.WriteAllText(Path.Combine(logs, $"tenet-x{i}.log"), string.Empty);
        }

        var inner = new CountingSink();
        var line = Redactor.Create([]).Value.Redact("hello");
        var checks = 0;
        using var sink = new LinkRefusingLogSink(repoRoot, inner, root =>
        {
            checks++;
            return LinkRefusingLogSink.AnyLink(root);
        });

        for (var i = 0; i < Lines; i++)
        {
            sink.Write(line);
        }

        Assert.Equal(1, checks);
        Assert.Equal(Lines, inner.Count);
    }

    public void Dispose() => Directory.Delete(repoRoot, recursive: true);

    private sealed class CountingSink : ILogSink
    {
        public int Count { get; private set; }

        public void Write(Redacted<string> line) => Count++;

        public void Dispose()
        {
        }
    }
}

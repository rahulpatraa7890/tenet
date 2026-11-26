using Tenet.Cli.Logging;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Tests.Logging;

// SPEC.md §5.9 and R-PERF-1: the link check runs once per sink, so a logs folder crowded with files (a repository
// can commit thousands) cannot make every log line slow enough to eat the 2 s hook budget.
// Time is the CPU time the process spends writing the lines, not elapsed time: on a busy machine elapsed time also
// counts every wait for a free core, while a scan per line costs CPU time however busy the machine is. The class runs
// alone in its collection, so no other test of this assembly adds CPU time. Reading it is not a clock read.
[Collection(CpuTimingCollection.Name)]
public sealed class LinkRefusingLogSinkTests : IDisposable
{
    private const int CrowdingFiles = 2_000;
    private const int Lines = 100;

    // Scanning 2,000 entries for every line takes seconds of CPU time; one scan plus 100 hand-offs takes a few
    // milliseconds.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(1);

    private readonly string repoRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void CrowdedLogsFolder_LinkCheckRunsOnce_AndEveryLineIsPassedOnQuickly()
    {
        var logs = Directory.CreateDirectory(LogFiles.LogsPath(repoRoot)).FullName;
        for (var i = 0; i < CrowdingFiles; i++)
        {
            File.WriteAllText(Path.Combine(logs, $"tenet-x{i}.log"), string.Empty);
        }

        var inner = new CountingSink();
        var line = Redactor.Create([]).Value.Redact("hello");
        using var sink = new LinkRefusingLogSink(repoRoot, inner);

        var before = Environment.CpuUsage.TotalTime;
        for (var i = 0; i < Lines; i++)
        {
            sink.Write(line);
        }

        var cpuTime = Environment.CpuUsage.TotalTime - before;

        Assert.Equal(Lines, inner.Count);
        Assert.True(cpuTime < Bound, $"{Lines} lines took {(long)cpuTime.TotalMilliseconds} ms of CPU time");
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

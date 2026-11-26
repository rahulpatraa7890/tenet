using Tenet.Cli.Logging;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Tests.Logging;

// SPEC.md §5.9 and R-PERF-1 (owner decision 2026-11-26, T1.13): Tenet keeps at most 7 log files, so a .tenet/logs with
// more than 32 entries is abnormal (a repository can commit thousands to slow every hook) and gets no log. The check
// runs once per sink and reads at most 33 entries of the listing, using the attributes the listing returns. The tests
// count checks and entries read instead of timing them, so they hold however fast or slow the machine is.
public sealed class LinkRefusingLogSinkTests : IDisposable
{
    private const int CrowdingFiles = 2_000;
    private const int Lines = 100;

    private readonly string repoRoot = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void CrowdedLogsFolder_GetsNoLog_TheCheckRunsOnce_AndReadsAtMost33Entries()
    {
        Crowd(CrowdingFiles);
        var inner = new CountingSink();
        var checks = 0;
        var entriesRead = 0;
        using var sink = new LinkRefusingLogSink(repoRoot, inner, root =>
        {
            checks++;
            return LinkRefusingLogSink.Refused(root, folder => Counted(folder.EnumerateFileSystemInfos(), () => entriesRead++));
        });

        WriteLines(sink);

        Assert.Equal(1, checks);
        Assert.Equal(0, inner.Count);
        Assert.InRange(entriesRead, 1, 33);
    }

    // The limit: 32 entries are still logged, 33 are not.
    [Theory]
    [InlineData(32, Lines)]
    [InlineData(33, 0)]
    public void ALogsFolderWithMoreThan32Entries_IsRefused(int entries, int linesPassedOn)
    {
        Crowd(entries);
        var inner = new CountingSink();
        using var sink = new LinkRefusingLogSink(repoRoot, inner);

        WriteLines(sink);

        Assert.Equal(linesPassedOn, inner.Count);
    }

    public void Dispose() => Directory.Delete(repoRoot, recursive: true);

    private static IEnumerable<FileSystemInfo> Counted(IEnumerable<FileSystemInfo> entries, Action read)
    {
        foreach (var entry in entries)
        {
            read();
            yield return entry;
        }
    }

    private static void WriteLines(LinkRefusingLogSink sink)
    {
        var line = Redactor.Create([]).Value.Redact("hello");
        for (var i = 0; i < Lines; i++)
        {
            sink.Write(line);
        }
    }

    private void Crowd(int files)
    {
        var logs = Directory.CreateDirectory(LogFiles.LogsPath(repoRoot)).FullName;
        for (var i = 0; i < files; i++)
        {
            File.WriteAllText(Path.Combine(logs, $"tenet-x{i}.log"), string.Empty);
        }
    }

    private sealed class CountingSink : ILogSink
    {
        public int Count { get; private set; }

        public void Write(Redacted<string> line) => Count++;

        public void Dispose()
        {
        }
    }
}

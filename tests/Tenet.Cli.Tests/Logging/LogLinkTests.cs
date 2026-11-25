using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Logging;

// SPEC.md §5.9, R-TEST-11: a repository is untrusted, so a link at .tenet, .tenet/logs or a log file must not redirect
// log writes or old-log deletion outside it. Tenet writes no log and deletes no file, and does not throw.
public sealed class LogLinkTests : IDisposable
{
    private const string ForeignContent = "foreign data";

    private readonly string repoRoot = NewTempFolder();
    private readonly string outside = NewTempFolder();

    public LogLinkTests()
    {
        // Seven files that look like old logs: one more log file would make retention delete the oldest.
        for (var day = 1; day <= 7; day++)
        {
            File.WriteAllText(Path.Combine(outside, $"tenet-2026010{day}.log"), ForeignContent);
        }
    }

    [Fact]
    public void LogsFolderIsAJunctionOrSymlinkOutsideTheRepo_NothingIsWrittenOrDeleted()
    {
        Directory.CreateDirectory(Path.Combine(repoRoot, ".tenet"));
        CreateDirectoryLink(Path.Combine(repoRoot, ".tenet", "logs"), outside);

        LogSomeLines();

        AssertOutsideUntouched();
    }

    [Fact]
    public void DotTenetFolderIsAJunctionOrSymlink_NothingIsWrittenOrDeleted()
    {
        var fakeTenet = Path.Combine(outside, "fake-tenet");
        Directory.CreateDirectory(Path.Combine(fakeTenet, "logs"));
        CreateDirectoryLink(Path.Combine(repoRoot, ".tenet"), fakeTenet);

        LogSomeLines();

        Assert.Empty(Directory.GetFiles(Path.Combine(fakeTenet, "logs")));
        AssertOutsideUntouched();
    }

    [Fact]
    public void AnyLinkInsideTheLogsFolder_EvenOneNotNamedLikeALog_NothingIsWritten()
    {
        var logs = Directory.CreateDirectory(Path.Combine(repoRoot, ".tenet", "logs")).FullName;
        var link = Path.Combine(logs, "Elsewhere");
        CreateDirectoryLink(link, outside);

        LogSomeLines();

        Assert.Equal([link], Directory.GetFileSystemEntries(logs));
        AssertOutsideUntouched();
    }

    [Fact]
    public void ALogFileIsASymlinkOutsideTheRepo_NothingIsWrittenOrDeleted()
    {
        var logs = Directory.CreateDirectory(Path.Combine(repoRoot, ".tenet", "logs")).FullName;
        var linkedFile = Path.Combine(logs, "tenet-20260101.log");
        try
        {
            File.CreateSymbolicLink(linkedFile, Path.Combine(outside, "tenet-20260101.log"));
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("This machine does not allow creating a file symbolic link: " + exception.Message);
        }

        LogSomeLines();

        Assert.Equal([linkedFile], Directory.GetFiles(logs));
        AssertOutsideUntouched();
    }

    public void Dispose()
    {
        // Links are removed on their own first (never recursively), so cleaning up cannot reach what they point to.
        foreach (var link in new[] { Path.Combine(repoRoot, ".tenet", "logs", "Elsewhere"), Path.Combine(repoRoot, ".tenet", "logs"), Path.Combine(repoRoot, ".tenet") })
        {
            if (new DirectoryInfo(link).LinkTarget is not null)
            {
                Directory.Delete(link);
            }
        }

        Directory.Delete(repoRoot, recursive: true);
        Directory.Delete(outside, recursive: true);
    }

    private void LogSomeLines()
    {
        var thrown = Record.Exception(() =>
        {
            using var factory = CompositionRoot.CreateLoggerFactory(repoRoot, Redactor.Create([]).Value, new FixedClock());
            var logger = factory.CreateLogger("test");
            for (var i = 0; i < 3; i++)
            {
                logger.LogWarning("line {Number}", i);
            }
        });

        Assert.Null(thrown);
    }

    private void AssertOutsideUntouched()
    {
        var files = Directory.GetFiles(outside).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Enumerable.Range(1, 7).Select(day => $"tenet-2026010{day}.log"), files);
        Assert.All(Directory.GetFiles(outside), file => Assert.Equal(ForeignContent, File.ReadAllText(file)));
    }

    // A junction needs no admin rights on Windows; elsewhere a directory symbolic link needs none either.
    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var startInfo = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("cmd did not start.");
        process.WaitForExit(TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, "mklink /J failed: " + process.StandardError.ReadToEnd());
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    private static string NewTempFolder() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 11, 25, 9, 30, 15, TimeSpan.Zero);
    }
}

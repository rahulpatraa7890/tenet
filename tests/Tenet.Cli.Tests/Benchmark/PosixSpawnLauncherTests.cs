using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The macOS launcher of the hook-start benchmark (SPEC.md §7.23; DECISIONS W4-f T4.12-2) on small shell programs: it runs
/// them as asked, times them to their exit, and leaves no descriptor or process behind. In the benchmark's collection, so
/// nothing else in the assembly starts processes meanwhile, but not in its category: they run in the normal test step.
/// </summary>
[Collection(BenchmarkCollection.Name)]
[SupportedOSPlatform("macos")]
public sealed class PosixSpawnLauncherTests : IDisposable
{
    private const string Shell = "/bin/sh";
    private const int LargeSize = 1_000_000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly string folder = Directory.CreateTempSubdirectory("tenet-tests-spawn-").FullName;

    public PosixSpawnLauncherTests() => Assert.SkipUnless(OperatingSystem.IsMacOS(), "posix_spawn is used on macOS only.");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Run_PassesInputArgumentsEnvironmentAndFolder_AndReturnsBothOutputsAndTheExitCode()
    {
        var run = Run("cat; echo \"$1|$TENET_SPAWN_TEST|$(basename \"$PWD\")\"; echo problem >&2; exit 3", "hé llo\n"u8.ToArray(), "a b");

        Assert.Equal((3, $"hé llo\na b|valüe|{Path.GetFileName(folder)}\n", "problem\n"), (run.ExitCode, run.Stdout, run.Stderr));
    }

    [Fact]
    public void Run_OfAProgramThatEndsWithoutReadingItsInput_ReturnsItsExitCode()
    {
        Assert.Equal(7, Run("exit 7", new byte[LargeSize]).ExitCode);
    }

    [Fact]
    public void Run_OfAProgramThatFillsBothOutputsBeforeItReads_DoesNotBlock()
    {
        var run = Run(
            $"head -c {LargeSize} /dev/zero | tr '\\0' e >&2; head -c {LargeSize} /dev/zero | tr '\\0' o; cat | wc -c >&2",
            new byte[LargeSize]);

        Assert.Equal((0, LargeSize), (run.ExitCode, run.Stdout.Length));
        Assert.Equal(LargeSize.ToString(CultureInfo.InvariantCulture), run.Stderr[LargeSize..].Trim());
    }

    [Fact]
    public void Run_OfAProgramEndedByASignal_Returns128PlusTheSignal()
    {
        Assert.Equal(128 + 9, Run("kill -9 $$", []).ExitCode);
    }

    [Fact]
    public void Run_OfAMissingProgram_Throws()
    {
        Assert.Throws<Win32Exception>(() => new PosixSpawnLauncher(Limit).Run(Path.Combine(folder, "none"), [], Variables(), [], folder, Token));
    }

    // The time ends at the exit, not when the outputs close, and it counts a wait before the input is read.
    [Theory]
    [InlineData("exec >&- 2>&-; sleep 0.2")]
    [InlineData("sleep 0.2; cat > /dev/null")]
    public void Run_CountsTheWholeLifeOfTheProgram(string script)
    {
        Assert.True(Run(script, "x"u8.ToArray()).Elapsed >= TimeSpan.FromMilliseconds(200));
    }

    [Theory]
    [InlineData("sleep 300")]
    [InlineData("exec >&- 2>&-; sleep 300")]
    public void Run_OfAProgramPastTheLimit_KillsItAndThrows(string script)
    {
        var clock = Stopwatch.StartNew();

        Assert.ThrowsAny<OperationCanceledException>(
            () => new PosixSpawnLauncher(TimeSpan.FromMilliseconds(500)).Run(Shell, ["-c", script], Variables(), [], folder, Token));

        Assert.True(clock.Elapsed < Limit);
        Assert.Empty(Zombies());
    }

    [Fact]
    public void Run_GivesTheProgramOnlyItsStandardDescriptors()
    {
        var held = Enumerable.Range(0, 30).Select(i => new FileStream(Path.Combine(folder, $"held{i}"), FileMode.Create)).ToList();
        try
        {
            // ls opens the folder it lists, so it shows a few more than three.
            var seen = Run("exec ls /dev/fd", []).Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            Assert.InRange(seen.Length, 3, 8);
        }
        finally
        {
            held.ForEach(file => file.Dispose());
        }
    }

    [Fact]
    public void ManyRuns_LeaveNoDescriptorAndNoZombie()
    {
        Run("exit 0", []);
        var before = OpenDescriptors();

        for (var i = 0; i < 40; i++)
        {
            Run("cat > /dev/null; echo done", "x"u8.ToArray());
            Assert.Throws<Win32Exception>(() => new PosixSpawnLauncher(Limit).Run(Path.Combine(folder, "none"), [], Variables(), [], folder, Token));
        }

        // The test host may open a few of its own meanwhile; one leak per run would be 40 or more.
        Assert.InRange(OpenDescriptors(), 0, before + 10);
        Assert.Empty(Zombies());
    }

    private static int OpenDescriptors() => Directory.GetFileSystemEntries("/dev/fd").Length;

    // Children of this process that have ended but were not reaped.
    private List<string> Zombies()
    {
        var own = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        var children = Run("ps -A -o ppid= -o stat= -o comm=", []).Stdout.Split('\n')
            .Where(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var parent, _, ..] && parent == own)
            .ToList();

        // The listing itself runs as a child, so an empty list would mean it was not read correctly.
        Assert.NotEmpty(children);
        return [.. children.Where(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1].StartsWith('Z'))];
    }

    private TimedRun Run(string script, byte[] stdin, params string[] args) =>
        new PosixSpawnLauncher(Limit).Run(Shell, ["-c", script, "sh", .. args], Variables(), stdin, folder, Token);

    private static Dictionary<string, string> Variables()
    {
        var variables = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .ToDictionary(variable => (string)variable.Key, variable => (string?)variable.Value ?? "", StringComparer.Ordinal);
        variables["TENET_SPAWN_TEST"] = "valüe";
        return variables;
    }
}

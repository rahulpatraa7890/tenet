using Xunit.Sdk;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The hook-start measurement fails for a slow program (SPEC.md §7.23; DECISIONS W4-f T4.12-2): a shell script in place of
/// tenet, through the same launcher, runs and target as the benchmark. Not on Windows, which has no such script to start;
/// Linux uses the launcher Windows uses.
/// </summary>
[Collection(BenchmarkCollection.Name)]
public sealed class HookStartTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("tenet-tests-hook-start-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task HookStart_OfASlowProgram_FailsTheTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The slow program is a shell script.");
        var program = Path.Combine(folder, "slow-tenet");
        File.WriteAllText(program, "#!/bin/sh\ncat > /dev/null\nsleep 0.12\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var timings = await new HookStart(program, folder).MeasureAsync(TestContext.Current.CancellationToken);

        Assert.True(timings.P95 >= TimeSpan.FromMilliseconds(120), timings.Summary);
        Assert.ThrowsAny<XunitException>(() => HookStart.AssertUnderTarget(timings));
    }
}

using System.Diagnostics;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// IInteractiveProcessRunner on SystemProcessRunner (SPEC.md §6, §7.7; DECISIONS P3-9 (j)): the program the developer
// named in $EDITOR runs with the terminal's streams, an argument list and no shell, and returns its exit code. The real
// git stands in for an editor, as in SystemProcessRunnerTests; none of these git calls reads standard input.
[Trait("Category", "Integration")]
[Collection(ProcessIntegrationCollection.Name)]
public sealed class InteractiveProcessRunnerTests
{
    private static readonly TimeSpan GenerousLimit = TimeSpan.FromSeconds(30);

    private readonly IInteractiveProcessRunner runner = new SystemProcessRunner();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR09_AProgramThatSucceeds_ReturnsExitCodeZero()
    {
        var result = await runner.RunInteractiveAsync("git", ["--version"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(0, result.Value);
    }

    [Fact]
    public async Task FR09_AProgramThatFails_ReturnsItsExitCode()
    {
        var result = await runner.RunInteractiveAsync("git", ["tenet-no-such-command"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.NotEqual(0, result.Value);
    }

    // R-AOT-5: the temporary file's path reaches the editor as one argument, exactly as given, even with spaces and
    // characters a shell would read.
    [Fact]
    public async Task FR09_EachArgument_ReachesTheProgramExactly_NeverThroughAShell()
    {
        var folder = Directory.CreateTempSubdirectory("tenet-tests-interactive-");
        try
        {
            var target = Path.Combine(folder.FullName, "a b; echo $(whoami)");

            var result = await runner.RunInteractiveAsync("git", ["init", "--quiet", target], Token);

            Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
            Assert.Equal(0, result.Value);
            Assert.True(Directory.Exists(Path.Combine(target, ".git")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task FR09_AProgramThatDoesNotExist_IsProcessStartFailed()
    {
        var result = await runner.RunInteractiveAsync("tenet-no-such-editor-" + Guid.NewGuid().ToString("N"), ["x.yml"], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
    }

    [Fact]
    public async Task FR09_Cancellation_StopsTheProgramAndThrows()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        caller.CancelAfter(TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunInteractiveAsync("git", ["-c", "alias.tenet-test-sleep=!sleep 120", "tenet-test-sleep"], caller.Token));

        Assert.True(stopwatch.Elapsed < GenerousLimit, $"Cancellation took {stopwatch.Elapsed}.");
    }
}

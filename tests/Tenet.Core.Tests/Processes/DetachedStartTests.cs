using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// SPEC.md §6 (IProcessRunner row), DECISIONS P2-21, P2-32 (a): SystemProcessRunner itself starts Tenet detached. The
// child runs in the given folder with its own redirected streams; when the standard handles cannot be made
// non-inheritable, nothing is started. Tests start git (`git init`), whose effect in the folder shows that it ran;
// the real executable path is covered through tenet itself (Tenet.Cli.Tests, DetachedLearnProcessTests).
[Trait("Category", "Integration")]
[Collection(ProcessIntegrationCollection.Name)]
public sealed class DetachedStartTests : IDisposable
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);

    private readonly string folder = Directory.CreateTempSubdirectory("tenet-detach-").FullName;

    public void Dispose()
    {
        // git may still be finishing; a failed clean-up of a temp folder is not a test failure.
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task StartDetached_RunsTheChild_InTheGivenFolder()
    {
        var runner = new SystemProcessRunner();

        var started = runner.StartDetached("git", ["init", "--quiet"], folder);

        Assert.True(started.IsSuccess);
        await WaitForAsync(() => Directory.Exists(Path.Combine(folder, ".git")));
    }

    [Fact]
    public void StartDetached_WhenTheHandlesCannotBeMadeNonInheritable_StartsNothing()
    {
        var failure = new Error(ErrorCode.ProcessStartFailed, "planted");
        var runner = new SystemProcessRunner(() => Result.Failure(failure));

        var started = runner.StartDetached("git", ["init", "--quiet"], folder);

        Assert.Same(failure, started.Error);
        Thread.Sleep(TimeSpan.FromSeconds(1));
        Assert.False(Directory.Exists(Path.Combine(folder, ".git")));
    }

    [Fact]
    public void StartDetached_AMissingExecutable_IsProcessStartFailed()
    {
        var runner = new SystemProcessRunner();

        var started = runner.StartDetached(Path.Combine(folder, "no-such-program"), ["learn"], folder);

        Assert.Equal(ErrorCode.ProcessStartFailed, started.Error.Code);
    }

    [Fact]
    public void ClearingInheritance_OfThisProcess_Succeeds()
    {
        Assert.True(StandardHandleInheritance.Clear().IsSuccess);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Generous;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the detached child did not run in time.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}

using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Processes;

// SPEC.md §6 (IProcessRunner row), DECISIONS P2-21, P2-32 (a): SystemProcessRunner itself starts Tenet detached. The
// child runs in the given folder with its own redirected streams; when the standard handles cannot be made
// non-inheritable, nothing is started. Tests start git (`git init`), whose effect in the folder shows that it ran;
// the real executable path is covered through tenet itself (Tenet.Cli.Tests, DetachedLearnProcessTests).
[Trait("Category", "Integration")]
// Side effect: every test here except the planted failure clears the inherit flag of the test host's own standard handles
// for the rest of the run, so they sit in their own non-parallel collection (HandleInheritanceCollection).
[Collection(HandleInheritanceCollection.Name)]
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

    // DECISIONS P2-32 (h): git's per-hook variables point git at the committing index and folders; the detached learn
    // runs its own git calls later and must not inherit them.
    [Fact]
    public void TheDetachedChild_DoesNotInheritGitsHookVariables()
    {
        var saved = SystemProcessRunner.GitHookVariables.ToDictionary(name => name, name => Environment.GetEnvironmentVariable(name));
        try
        {
            foreach (var name in SystemProcessRunner.GitHookVariables)
            {
                Environment.SetEnvironmentVariable(name, "planted");
            }

            Environment.SetEnvironmentVariable("TENET_TEST_KEPT", "kept");
            var startInfo = SystemProcessRunner.CreateDetachedStartInfo("tenet", ["learn"], folder);

            Assert.All(SystemProcessRunner.GitHookVariables, name => Assert.False(startInfo.Environment.ContainsKey(name), name));
            Assert.Equal("kept", startInfo.Environment["TENET_TEST_KEPT"]);
            Assert.Equal(["learn"], startInfo.ArgumentList);
            Assert.Equal(folder, startInfo.WorkingDirectory);
        }
        finally
        {
            foreach (var (name, value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            Environment.SetEnvironmentVariable("TENET_TEST_KEPT", null);
        }
    }

    [Fact]
    public void TheGitHookVariables_AreTheListOfP2_32()
    {
        Assert.Equal(
            ["GIT_INDEX_FILE", "GIT_DIR", "GIT_WORK_TREE", "GIT_PREFIX", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_QUARANTINE_PATH"],
            SystemProcessRunner.GitHookVariables);
    }

    // DECISIONS P2-32 (h): only a process that is tenet itself starts learn; under `dotnet` the name `learn` could resolve
    // to a repository's own tools or global.json, so the start is refused and nothing runs.
    [Fact]
    public void StartTenet_FromAProcessThatIsNotTenet_IsRefused_AndStartsNothing()
    {
        var runner = new SystemProcessRunner(() => throw new InvalidOperationException("must not get this far"));

        var started = runner.StartTenet(Path.Combine(folder, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"), ["learn"], folder);

        Assert.Equal(ErrorCode.ProcessStartFailed, started.Error.Code);
        Assert.Contains("not tenet", started.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void StartTenet_WithoutAProcessPath_IsRefused()
    {
        Assert.Equal(ErrorCode.ProcessStartFailed, new SystemProcessRunner().StartTenet(null, ["learn"], folder).Error.Code);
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

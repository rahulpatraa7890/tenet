using System.Diagnostics;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §7.11 (owner decision 2026-11-26, T1.15 security review): git really runs the hook scripts init leaves
// behind. A fake `tenet` on the PATH of the git process records each call and exits with a chosen code, so the tests
// show that an existing failing hook still blocks the commit, that Tenet still runs when the script ends in `exit 0`,
// and that a block from Tenet stops the commit.
[Trait("Category", "Integration")]
public sealed class HookScriptExecutionTests : IAsyncLifetime
{
    private TempRepository repository = null!;
    private string fakeBin = null!;
    private string callLog = null!;

    public async ValueTask InitializeAsync()
    {
        repository = await TempRepository.CreateAsync();
        fakeBin = Directory.CreateDirectory(Path.Combine(repository.Outside, "fake-bin")).FullName;
        callLog = Path.Combine(repository.Outside, "tenet-calls.log");
        repository.Write("a.txt", "a\n");
        await repository.GitAsync("add", "a.txt");
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR16_ExistingFailingPreCommit_StillBlocksTheCommit()
    {
        WriteHook("pre-commit", "#!/bin/sh\nfalse\n");
        await InitRun.RunAsync(repository);
        FakeTenet(exitCode: 0);

        var commit = await CommitAsync();

        Assert.NotEqual(0, commit);
        Assert.Contains("hook git pre-commit", Calls(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_ExistingPreCommitEndingInExitZero_StillRunsTenet_AndTenetCanBlock()
    {
        WriteHook("pre-commit", "#!/bin/sh\necho checked\nexit 0\n");
        await InitRun.RunAsync(repository);
        FakeTenet(exitCode: 1);

        var commit = await CommitAsync();

        Assert.NotEqual(0, commit);
        Assert.Contains("hook git pre-commit", Calls(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_ExistingPreCommitEndingInExec_StillRunsTenet()
    {
        WriteHook("pre-commit", "#!/bin/sh\nexec true\n");
        await InitRun.RunAsync(repository);
        FakeTenet(exitCode: 1);

        Assert.NotEqual(0, await CommitAsync());
        Assert.Contains("hook git pre-commit", Calls(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_ExistingScriptWithATrailingBackslash_RunsTenetAndThenItself()
    {
        WriteHook("pre-commit", "#!/bin/sh\necho a \\");
        await InitRun.RunAsync(repository);
        FakeTenet(exitCode: 0);

        Assert.Equal(0, await CommitAsync());
        Assert.Contains("hook git pre-commit", Calls(), StringComparison.Ordinal);
    }

    // A script with no #! line (husky 9 style) is run by sh, as husky runs it; git alone cannot exec it.
    [Theory]
    [InlineData("echo a \\\n", 0, 0)]
    [InlineData("false\n", 0, 1)]
    [InlineData("exit 0\n", 3, 3)]
    public async Task FR16_ScriptWithoutInterpreterLine_RunBySh_RunsTenetFirstAndKeepsItsStatus(string script, int tenetExitCode, int expectedExitCode)
    {
        repository.Write(".husky/pre-commit", script);
        await InitRun.RunAsync(repository);
        FakeTenet(tenetExitCode);

        var exitCode = await RunAsync(Shell(), [repository.PathOf(Path.Combine(".husky", "pre-commit"))]);

        Assert.Equal(expectedExitCode, exitCode);
        Assert.Contains("hook git pre-commit", Calls(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_PassingHooks_CommitSucceedsAndBothHooksRunTenet()
    {
        WriteHook("pre-commit", "#!/bin/sh\necho checked\n");
        await InitRun.RunAsync(repository);
        FakeTenet(exitCode: 0);

        Assert.Equal(0, await CommitAsync());
        Assert.Contains("hook git pre-commit", Calls(), StringComparison.Ordinal);
        Assert.Contains("hook git post-commit", Calls(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_NewPreCommit_ABlockFromTenetStopsTheCommit()
    {
        await InitRun.RunAsync(repository);
        FakeTenet(exitCode: 1);

        Assert.NotEqual(0, await CommitAsync());
    }

    private void WriteHook(string hook, string content)
    {
        var path = repository.PathOf(Path.Combine(".git", "hooks", hook));
        File.WriteAllText(path, content);
        MakeExecutable(path);
    }

    // A shell script named `tenet`: appends its arguments to the call log and exits with the given code.
    private void FakeTenet(int exitCode)
    {
        var path = Path.Combine(fakeBin, "tenet");
        File.WriteAllText(path, $"#!/bin/sh\necho \"$@\" >> '{callLog.Replace('\\', '/')}'\nexit {exitCode}\n");
        MakeExecutable(path);
    }

    private string Calls() => File.Exists(callLog) ? File.ReadAllText(callLog) : "";

    private Task<int> CommitAsync() => RunAsync("git", ["-C", repository.Root, "commit", "--quiet", "-m", "test"]);

    // The POSIX shell: /bin/sh, or on Windows the sh.exe of Git for Windows (git hooks run with it there).
    private static string Shell()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "/bin/sh";
        }

        var startInfo = new ProcessStartInfo("git", "--exec-path") { UseShellExecute = false, RedirectStandardOutput = true };
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git did not start.");
        var execPath = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        var shell = Path.GetFullPath(Path.Combine(execPath, "..", "..", "..", "bin", "sh.exe"));
        if (!File.Exists(shell))
        {
            Assert.Skip("Git for Windows' sh.exe was not found next to git: " + shell);
        }

        return shell;
    }

    private async Task<int> RunAsync(string program, string[] arguments)
    {
        var startInfo = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["PATH"] = fakeBin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        await Task.WhenAll(output, error);
        return process.ExitCode;
    }

    private static void MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}

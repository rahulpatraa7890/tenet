namespace Tenet.Cli.Tests.Init;

// R-TEST-10, T4.13: a hook script the project commits (a core.hooksPath folder in the repository, or husky's .husky)
// holds the LF line init wrote, and git checks it out again with CRLF line ends (core.autocrlf=true, as on many Windows
// machines). A second init must find the line init wrote and change nothing.
[Trait("Category", "Integration")]
public sealed class CrlfCheckoutHookScriptTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync()
    {
        repository = await TempRepository.CreateAsync();
        repository.Write(".tenet/config.yml", "version: 1\nlearning:\n  auto: false\n");
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    public static TheoryData<string, string> Setups => new()
    {
        { ".githooks", "#!/bin/sh\necho own\n" },
        { ".husky", "#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n\necho own\n" },
    };

    [Theory]
    [MemberData(nameof(Setups))]
    public async Task FR16_CommittedHookScripts_CheckedOutWithCrlf_ASecondInitChangesNothing(string folder, string script)
    {
        await CommitAndCheckOutWithCrlfAsync(folder, script);
        var before = repository.Snapshot();

        var init = await InitRun.RunAsync(repository);

        Assert.True(init.ExitCode == 0, init.ToString());
        Assert.Equal(before, repository.Snapshot());
    }

    // The project's hooks folder with a pre-commit script, init, a commit of the scripts, and a fresh checkout of them
    // with core.autocrlf=true, which gives every line a CRLF end.
    private async Task CommitAndCheckOutWithCrlfAsync(string folder, string script)
    {
        await repository.GitAsync("config", "core.hooksPath", folder);
        repository.Write($"{folder}/pre-commit", script);
        var init = await InitRun.RunAsync(repository);
        Assert.True(init.ExitCode == 0, init.ToString());

        // The scripts call `tenet`, which is not installed here: the set-up commit runs no hook.
        var noHooks = Directory.CreateDirectory(Path.Combine(repository.Outside, "no-hooks")).FullName;
        await repository.GitAsync("add", "--", folder);
        await repository.GitAsync("-c", "core.hooksPath=" + noHooks.Replace('\\', '/'), "commit", "--quiet", "-m", "hooks");

        await repository.GitAsync("config", "core.autocrlf", "true");
        foreach (var hook in new[] { "pre-commit", "post-commit" })
        {
            File.Delete(repository.PathOf(Path.Combine(folder, hook)));
        }

        await repository.GitAsync("checkout", "--", folder);
        Assert.Contains("# tenet\r\n", repository.Read($"{folder}/pre-commit"), StringComparison.Ordinal);
    }
}

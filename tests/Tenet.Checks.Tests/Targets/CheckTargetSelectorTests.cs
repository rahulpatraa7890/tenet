using Tenet.Checks.Targets;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.Targets;

// The selection of `tenet check` around git failures (SPEC.md §7.8; DECISIONS T4.5-a1, review C1).
[Trait("Category", "Integration")]
public sealed class CheckTargetSelectorTests : IAsyncLifetime
{
    private readonly string root = Directory.CreateTempSubdirectory("tenet-tests-selector-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var init = await new SystemProcessRunner().RunAsync(new ProcessRequest("git", ["-C", root, "init", "--quiet"], int.MaxValue), Token);
        Assert.True(init.IsSuccess && init.Value.ExitCode == 0);
    }

    public ValueTask DisposeAsync()
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(root, recursive: true);
        return ValueTask.CompletedTask;
    }

    // A repository with a large untracked tree that is not ignored: the failure says what to do.
    [Fact]
    public async Task AnUntrackedListingOverItsLimit_FailsWithAHint()
    {
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));
        var git = new GitClient(runner, GitLocators.OnPath(), root);
        var index = new GitIndex(runner, GitLocators.OnPath(), root);
        var selector = new CheckTargetSelector(git, git, new TooManyUntrackedFiles(), index, root);

        var result = await selector.SelectAsync(CheckMode.Changed, ci: false, changedLinesOnly: true, only: null, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
        Assert.Contains(".gitignore", result.Error.Message, StringComparison.Ordinal);
    }

    private sealed class TooManyUntrackedFiles : IGitUntrackedFiles
    {
        public Task<Result<IReadOnlyList<string>>> UntrackedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<string>>.Failure(new Error(ErrorCode.ProcessOutputTooLarge, "git output over 1048576 bytes.")));
    }
}

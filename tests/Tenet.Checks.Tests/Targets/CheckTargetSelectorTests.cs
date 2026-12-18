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

        var result = await selector.SelectAsync(CheckMode.Changed, ci: false, changedLinesOnly: true, only: null, include: null, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, result.Error.Code);
        Assert.Contains(".gitignore", result.Error.Message, StringComparison.Ordinal);
    }

    // Review F2: a selection narrowed by a file filter (pre-commit: the files some rule matches) reads no staged content of
    // a file outside it; without a filter (tenet check --staged) every partly staged file is read, as before.
    [Theory]
    [InlineData(true, new[] { "src/a.ts" })]
    [InlineData(false, new[] { "docs/x.md", "src/a.ts" })]
    public async Task FR10_AStagedSelectionNarrowedByAFilter_ReadsOnlyTheFilesItKeeps(bool narrowed, string[] read)
    {
        await PartlyStageAsync("src/a.ts");
        await PartlyStageAsync("docs/x.md");
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));
        var git = new GitClient(runner, GitLocators.OnPath(), root);
        var changes = new CountingChanges(git);
        var index = new GitIndex(runner, GitLocators.OnPath(), root);
        var selector = new CheckTargetSelector(git, changes, index, index, root);
        Func<string, bool>? include = narrowed ? file => file.StartsWith("src/", StringComparison.Ordinal) : null;

        var result = await selector.SelectAsync(CheckMode.Staged, ci: false, changedLinesOnly: true, only: null, include, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? "" : result.Error.Message);
        Assert.Equal(read, changes.Shown.Order(StringComparer.Ordinal));
        Assert.Equal(read, result.Value.Files.Order(StringComparer.Ordinal));
        Assert.Equal(read, result.Value.StagedFiles.Keys.Order(StringComparer.Ordinal));
    }

    // Stages `file` with one line, then changes it again in the working tree, so it is partly staged.
    private async Task PartlyStageAsync(string file)
    {
        var path = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "staged\n", Token);
        var add = await new SystemProcessRunner().RunAsync(new ProcessRequest("git", ["-C", root, "add", "--", file], int.MaxValue), Token);
        Assert.True(add.IsSuccess && add.Value.ExitCode == 0);
        await File.WriteAllTextAsync(path, "staged\nunstaged\n", Token);
    }

    // The git changes of the repository, recording each file whose staged content is read.
    private sealed class CountingChanges(IGitChanges inner) : IGitChanges
    {
        public List<string> Shown { get; } = [];

        public Task<Result<IReadOnlyList<DiffHunk>>> UnstagedDiffAsync(CancellationToken cancellationToken) => inner.UnstagedDiffAsync(cancellationToken);

        public Task<Result<IReadOnlyList<DiffHunk>>> CommitDiffAsync(string? parent, string commit, CancellationToken cancellationToken) =>
            inner.CommitDiffAsync(parent, commit, cancellationToken);

        public Task<Result<bool>> CommitExistsAsync(string revision, CancellationToken cancellationToken) => inner.CommitExistsAsync(revision, cancellationToken);

        public Task<Result<bool>> IsShallowAsync(CancellationToken cancellationToken) => inner.IsShallowAsync(cancellationToken);

        public Task<Result<string>> ShowStagedFileAsync(string path, CancellationToken cancellationToken)
        {
            Shown.Add(path);
            return inner.ShowStagedFileAsync(path, cancellationToken);
        }
    }

    private sealed class TooManyUntrackedFiles : IGitUntrackedFiles
    {
        public Task<Result<IReadOnlyList<string>>> UntrackedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<string>>.Failure(new Error(ErrorCode.ProcessOutputTooLarge, "git output over 1048576 bytes.")));
    }
}

using Tenet.Cli.Init;
using Tenet.Cli.Tests.Init;
using Tenet.Cli.Uninstall;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Uninstall;

// `tenet uninstall --purge` fails closed (SPEC.md §5.7, §7.15): a file whose tracked state git cannot report is kept.
public sealed class PurgeStepTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR20_TrackedCheckFails_EveryFileIsKeptAndReported()
    {
        repository.Write(".tenet/tenet.db", "db");
        repository.Write(".tenet/logs/tenet-20261126.log", "line\n");
        var git = new FakeGitClient();
        var step = new PurgeStep(new GuardedDeletions(), git, new NestedRepositoryCheck(git));

        var messages = await step.RunAsync(new UninstallContext(repository.Root, new HashSet<InstalledItem>()), TestContext.Current.CancellationToken);

        Assert.Equal("db", repository.Read(".tenet/tenet.db"));
        Assert.Equal("line\n", repository.Read(".tenet/logs/tenet-20261126.log"));
        Assert.Contains(messages, message => message.Outcome == InitOutcome.Refused && message.Text.Contains(".tenet/tenet.db", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Outcome == InitOutcome.Refused && message.Text.Contains(".tenet/logs/tenet-20261126.log", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.Outcome == InitOutcome.Changed);
        Assert.Equal([".tenet/logs/tenet-20261126.log", ".tenet/tenet.db"], git.Asked.Order(StringComparer.Ordinal));
    }

    // Answers that no folder is a submodule; every tracked-file question fails.
    private sealed class FakeGitClient : IGitClient
    {
        public List<string> Asked { get; } = [];

        public Task<Result<bool>> IsTrackedAsync(string path, CancellationToken cancellationToken)
        {
            Asked.Add(path);
            return Task.FromResult(Result<bool>.Failure(new Error(ErrorCode.GitFailed, "git failed")));
        }

        public Task<Result<bool>> IsGitlinkAsync(string path, CancellationToken cancellationToken) => Task.FromResult(Result<bool>.Success(false));

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Purge does not read the log.");

        public Task<Result<string>> ShowFileAsync(string revision, string path, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Purge does not read files from git.");

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Purge does not diff.");

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Purge does not diff.");

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Purge does not look for hooks.");

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}

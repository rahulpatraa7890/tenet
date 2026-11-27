using Tenet.Cli.Init;
using Tenet.Cli.Tests.Init;
using Tenet.Cli.Uninstall;
using Tenet.Core.Git;
using Tenet.Core.Init;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Uninstall;

// `tenet uninstall --purge` fails closed (SPEC.md §5.7, §7.15): when git cannot report which files it tracks, every
// file is kept and named.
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
        var index = new FailingGitIndex();
        var step = new PurgeStep(new GuardedDeletions(), new CommittedFileGuard(index, new NoShortNames(), repository.Root));

        var messages = await step.RunAsync(new UninstallContext(repository.Root, new HashSet<InstalledItem>()), TestContext.Current.CancellationToken);

        Assert.Equal("db", repository.Read(".tenet/tenet.db"));
        Assert.Equal("line\n", repository.Read(".tenet/logs/tenet-20261126.log"));
        var refused = Assert.Single(messages, message => message.Outcome == InitOutcome.Refused);
        Assert.Contains("git failed", refused.Text, StringComparison.Ordinal);
        Assert.Contains("kept .tenet/tenet.db, .tenet/logs/tenet-20261126.log.", refused.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(messages, message => message.Outcome == InitOutcome.Changed);
        Assert.Contains(".tenet/tenet.db", Assert.Single(index.Asked));
        Assert.Contains(".tenet/logs/tenet-20261126.log", index.Asked[0]);
    }

    // Every index question fails, as git does with a broken index.
    private sealed class FailingGitIndex : IGitIndex
    {
        public List<IReadOnlyList<string>> Asked { get; } = [];

        public Task<Result<IReadOnlyList<GitIndexEntry>>> EntriesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
        {
            Asked.Add(paths);
            return Task.FromResult(Result<IReadOnlyList<GitIndexEntry>>.Failure(new Error(ErrorCode.GitFailed, "git failed")));
        }
    }

    private sealed class NoShortNames : IShortNames
    {
        public Result<string?> Of(string fullPath) => Result<string?>.Success(null);
    }
}

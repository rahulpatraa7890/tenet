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

    // R-SEC-16, SPEC.md §7.15 (owner decision 2026-12-08): at most 32 entries are read from .tenet/logs; with more, nothing
    // in that folder is purged and uninstall says so. The other folder is still purged.
    [Fact]
    public async Task RSec16_ALogsFolderWithMoreThan32Entries_IsNotPurged()
    {
        repository.Write(".tenet/tenet.db", "db");
        var logs = Enumerable.Range(1, 33).Select(day => $".tenet/logs/tenet-2026{day:0000}.log").ToList();
        logs.ForEach(log => repository.Write(log, "line\n"));

        var messages = await PurgeAsync();

        Assert.All(logs, log => Assert.Equal("line\n", repository.Read(log)));
        Assert.False(File.Exists(Path.Combine(repository.Root, ".tenet", "tenet.db")));
        var refused = Assert.Single(messages, message => message.Outcome == InitOutcome.Refused);
        Assert.Contains(".tenet/logs", refused.Text, StringComparison.Ordinal);
        Assert.Contains("32", refused.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RSec16_ALogsFolderWithExactly32Entries_IsPurged()
    {
        var logs = Enumerable.Range(1, 32).Select(day => $".tenet/logs/tenet-2026{day:0000}.log").ToList();
        logs.ForEach(log => repository.Write(log, "line\n"));

        var messages = await PurgeAsync();

        Assert.DoesNotContain(messages, message => message.Outcome == InitOutcome.Refused);
        Assert.False(Directory.Exists(Path.Combine(repository.Root, ".tenet", "logs")));
    }

    // Entries of any name count, not only Tenet's own: a repository can commit thousands of other files there.
    [Fact]
    public async Task RSec16_ATenetFolderWithMoreThan32Entries_KeepsTheDatabase()
    {
        repository.Write(".tenet/tenet.db", "db");
        for (var i = 0; i < 32; i++)
        {
            repository.Write($".tenet/other-{i:00}.txt", "x");
        }

        var messages = await PurgeAsync();

        Assert.Equal("db", repository.Read(".tenet/tenet.db"));
        Assert.Contains(messages, message => message.Outcome == InitOutcome.Refused && message.Text.Contains("32", StringComparison.Ordinal));
    }

    private Task<IReadOnlyList<InitMessage>> PurgeAsync() =>
        new PurgeStep(new GuardedDeletions(), new CommittedFileGuard(new EmptyGitIndex(), new NoShortNames(), repository.Root))
            .RunAsync(new UninstallContext(repository.Root, new HashSet<InstalledItem>()), TestContext.Current.CancellationToken);

    // An index that tracks nothing.
    private sealed class EmptyGitIndex : IGitIndex
    {
        public Task<Result<IReadOnlyList<GitIndexEntry>>> EntriesAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<GitIndexEntry>>.Success([]));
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

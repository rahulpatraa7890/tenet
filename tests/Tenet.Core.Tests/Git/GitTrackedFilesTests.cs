namespace Tenet.Core.Tests.Git;

// SPEC.md §5.7 (owner decision 2026-11-26): a .tenet/tenet.db, -wal, -shm or -journal that git tracks is refused, so
// doctor asks the hardened git client which of these files are in the index.
[Trait("Category", "Integration")]
public sealed class GitTrackedFilesTests : IAsyncLifetime
{
    private static readonly string[] DatabaseFiles = [".tenet/tenet.db", ".tenet/tenet.db-wal", ".tenet/tenet.db-shm", ".tenet/tenet.db-journal"];

    private TempGitRepository repository = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => repository = await TempGitRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR19_TrackedFiles_AreThoseInTheIndex()
    {
        repository.Write(".tenet/tenet.db", "planted");
        repository.Write(".tenet/tenet.db-wal", "planted");
        await repository.GitAsync("add", ".tenet/tenet.db-wal");
        await repository.CommitAllAsync("plant a database");
        repository.Write(".tenet/tenet.db-shm", "not added");

        var tracked = await repository.Client().TrackedFilesAsync(DatabaseFiles, Token);

        Assert.True(tracked.IsSuccess, tracked.IsSuccess ? null : tracked.Error.Message);
        Assert.Equal([".tenet/tenet.db", ".tenet/tenet.db-wal"], tracked.Value.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task FR19_NothingTracked_IsEmpty_AlsoInANewRepository()
    {
        repository.Write(".tenet/tenet.db", "local");

        var tracked = await repository.Client().TrackedFilesAsync(DatabaseFiles, Token);

        Assert.True(tracked.IsSuccess, tracked.IsSuccess ? null : tracked.Error.Message);
        Assert.Empty(tracked.Value);
    }

    // Only staged, not committed yet: still in the index, so still tracked.
    [Fact]
    public async Task FR19_StagedFile_IsTracked()
    {
        repository.Write(".tenet/tenet.db-journal", "planted");
        await repository.GitAsync("add", ".tenet/tenet.db-journal");

        var tracked = await repository.Client().TrackedFilesAsync(DatabaseFiles, Token);

        Assert.Equal([".tenet/tenet.db-journal"], tracked.Value);
    }
}

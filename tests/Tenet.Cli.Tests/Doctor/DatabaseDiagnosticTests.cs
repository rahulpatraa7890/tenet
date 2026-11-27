using Tenet.Cli.Doctor;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Doctor;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.Doctor;

// SPEC.md §5.7 (owner decision 2026-11-26): when Windows cannot give the 8.3 short name of an existing .tenet or database
// file, doctor cannot ask git about that spelling, so it fails closed: the database is refused, not opened.
[Trait("Category", "Integration")]
public sealed class DatabaseDiagnosticTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(".tenet")]
    [InlineData(".tenet/tenet.db")]
    public async Task FR20_AShortNameThatCannotBeRead_FailsClosed(string unreadable)
    {
        repository.Write(".tenet/tenet.db", "not opened");
        var shortNames = new FailingShortNames(Path.GetFullPath(repository.PathOf(unreadable)));
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));
        var guard = new CommittedFileGuard(new GitIndex(runner, repository.Root), shortNames, repository.Root);
        var databasePath = repository.PathOf(Path.Combine(".tenet", "tenet.db"));
        var check = new DatabaseDiagnostic(repository.Root, guard, new DatabaseInspector(databasePath, new SqliteConnectionFactory(databasePath)), 1);

        var result = await check.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains("no short name for", result.Message, StringComparison.Ordinal);
    }

    /// <summary>A short-name lookup that fails for one full path, as Windows can for an existing file; none elsewhere.</summary>
    private sealed class FailingShortNames(string failingPath) : IShortNames
    {
        public Result<string?> Of(string fullPath) =>
            string.Equals(Path.GetFullPath(fullPath), failingPath, StringComparison.OrdinalIgnoreCase)
                ? Result<string?>.Failure(new Error(ErrorCode.FileWriteFailed, $"no short name for {fullPath}"))
                : Result<string?>.Success(null);
    }
}

using Tenet.Cli.Doctor;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Doctor;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.Doctor;

// SPEC.md §5.7: the database check asks CommittedFileGuard before anything is opened. When Windows cannot give the 8.3
// short name of an existing .tenet or database file, doctor cannot ask git about that spelling, so it fails closed
// (owner decision 2026-11-26); when git cannot be asked at all, the check fails too.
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
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));

        var result = await RunAsync(runner, new FailingShortNames(Path.GetFullPath(repository.PathOf(unreadable))));

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains("no short name for", result.Message, StringComparison.Ordinal);

        // The refusal is not about a tracked file, so the hint does not send the developer to .gitignore.
        Assert.DoesNotContain(".gitignore", result.FixHint, StringComparison.Ordinal);
    }

    // A git that cannot be asked (it timed out, or failed) is not a refusal and not a pass: the check fails.
    [Theory]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.GitFailed)]
    public async Task FR20_GitThatCannotBeAsked_Fails(ErrorCode code)
    {
        repository.Write(".tenet/tenet.db", "not opened");

        var result = await RunAsync(new FailingRunner(code), new FailingShortNames(""));

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains("git could not say", result.Message, StringComparison.Ordinal);
    }

    // SPEC.md §7.14: a tenet installed without its native SQLite library cannot open the database. That is a failed check
    // with a fix hint, not an internal error, so doctor still prints every other check.
    [Fact]
    public async Task FR20_NativeSqliteLibraryMissing_FailsWithAReinstallHint()
    {
        repository.Write(".tenet/tenet.db", "SQLite format 3\0" + new string('\0', 84));
        var runner = new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60));

        var result = await RunAsync(runner, new FailingShortNames(""), new MissingLibraryConnections());

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains("e_sqlite3", result.Message, StringComparison.Ordinal);
        Assert.Contains("Reinstall Tenet with every file of its release archive", result.FixHint, StringComparison.Ordinal);
    }

    private Task<DiagnosticResult> RunAsync(IProcessRunner runner, IShortNames shortNames, ISqliteConnectionFactory? connections = null)
    {
        var guard = new CommittedFileGuard(new GitIndex(runner, GitLocators.OnPath(), repository.Root), shortNames, repository.Root);
        var databasePath = repository.PathOf(Path.Combine(".tenet", "tenet.db"));
        var inspector = new DatabaseInspector(databasePath, connections ?? new SqliteConnectionFactory(databasePath));
        var check = new DatabaseDiagnostic(repository.Root, guard, inspector, 1);
        return check.RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Connections as a tenet without its native SQLite library makes them: every open fails.</summary>
    private sealed class MissingLibraryConnections : ISqliteConnectionFactory
    {
        public Task<Microsoft.Data.Sqlite.SqliteConnection> OpenAsync(CancellationToken cancellationToken) => throw Missing();

        public Task<Microsoft.Data.Sqlite.SqliteConnection> OpenWithoutJournalChangeAsync(CancellationToken cancellationToken) => throw Missing();

        public Task<Microsoft.Data.Sqlite.SqliteConnection> OpenImmutableAsync(CancellationToken cancellationToken) => throw Missing();

        private static SqliteLibraryUnavailableException Missing() => new(new DllNotFoundException("e_sqlite3"));
    }

    /// <summary>A short-name lookup that fails for one full path, as Windows can for an existing file; none elsewhere.</summary>
    private sealed class FailingShortNames(string failingPath) : IShortNames
    {
        public Result<string?> Of(string fullPath) =>
            string.Equals(Path.GetFullPath(fullPath), failingPath, StringComparison.OrdinalIgnoreCase)
                ? Result<string?>.Failure(new Error(ErrorCode.FileWriteFailed, $"no short name for {fullPath}"))
                : Result<string?>.Success(null);
    }

    /// <summary>A process runner whose every run fails with <paramref name="code"/>, as a hung or missing git does.</summary>
    private sealed class FailingRunner(ErrorCode code) : IProcessRunner
    {
        public Task<Result<ProcessOutput>> RunAsync(ProcessRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Result<ProcessOutput>.Failure(new Error(code, "git did not answer")));
    }
}

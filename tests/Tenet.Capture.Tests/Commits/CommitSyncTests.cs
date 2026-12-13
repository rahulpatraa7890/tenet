using System.Globalization;
using Microsoft.Extensions.Logging;
using Tenet.Capture.Commits;
using Tenet.Capture.Tests.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Capture.Tests.Commits;

// Plain `tenet sync` commit catch-up (SPEC.md §7.1 commits, owner decision 2026-11-26): walk back from HEAD, newest first,
// to the first commit whose sha is already stored, at most 500 commits (the log says when the limit is reached); on an
// empty database record HEAD only; record the commits found oldest first, so an original wins over a cherry-picked copy.
public sealed class CommitSyncTests
{
    private const int Limit = 500;
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 30, 0, TimeSpan.Zero);

    private readonly HistoryGitClient git = new();
    private readonly MemoryCommitStore store = new();
    private readonly RecordingLogger<CommitRecorder> log = new();
    private readonly CommitRecorder recorder;

    public CommitSyncTests() => recorder = new CommitRecorder(git, Redactor.Create([]).Value, store, log);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR01_EmptyDatabase_RecordsHeadOnly()
    {
        git.History = History(5);

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(1, recorded.Value);
        Assert.Equal([Sha(0)], store.Added.Select(commit => commit.Sha));
        Assert.Equal(("HEAD", 1), Assert.Single(git.Requests));
    }

    [Fact]
    public async Task FR01_HeadAlreadyStored_RecordsNothing()
    {
        git.History = History(5);
        store.Seed(Sha(0));

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(0, recorded.Value);
        Assert.Empty(store.Added);
    }

    [Fact]
    public async Task FR01_WalksBackToTheFirstStoredSha_AndRecordsTheNewOnesOldestFirst()
    {
        git.History = History(40);
        store.Seed(Sha(25));

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(25, recorded.Value);
        Assert.Equal(Enumerable.Range(0, 25).Reverse().Select(Sha), store.Added.Select(commit => commit.Sha));
        Assert.Empty(log.Warnings);
        Assert.All(git.Requests, request => Assert.Equal("HEAD", request.Revision));
    }

    // The original is older than its cherry-picked copy; recorded first, it keeps the patch id (the copy is dropped).
    [Fact]
    public async Task FR01_ACherryPickedCopy_IsRecordedAfterItsOriginal_SoTheOriginalWins()
    {
        git.History =
        [
            Commit(0, "patch-of-copy-and-original"),
            Commit(1, null),
            Commit(2, "patch-of-copy-and-original"),
            Commit(3, "older"),
        ];
        store.Seed(Sha(3));

        await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal([Sha(2), Sha(1)], store.Stored.Where(sha => sha != Sha(3)));
    }

    [Fact]
    public async Task FR01_NoStoredShaWithin500Commits_RecordsThe500NewestOldestFirst_AndLogsTheLimit()
    {
        git.History = History(Limit + 20);
        store.Seed("ffffffffffffffffffffffffffffffffffffffff");

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(Limit, recorded.Value);
        Assert.Equal(Sha(Limit - 1), store.Added[0].Sha);
        Assert.Equal(Sha(0), store.Added[^1].Sha);
        Assert.True(git.Requests.Max(request => request.MaxCount) <= Limit);
        Assert.Contains(log.Warnings, warning => warning.Contains("500", StringComparison.Ordinal));
    }

    // A history shorter than the walk (a new branch, the stored commits elsewhere) is recorded whole, with no warning.
    [Fact]
    public async Task FR01_HistoryEndsBeforeAStoredSha_RecordsItAll_WithoutAWarning()
    {
        git.History = History(3);
        store.Seed("ffffffffffffffffffffffffffffffffffffffff");

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(3, recorded.Value);
        Assert.Equal([Sha(2), Sha(1), Sha(0)], store.Added.Select(commit => commit.Sha));
        Assert.Empty(log.Warnings);
    }

    [Fact]
    public async Task GitFails_ReturnsItsError_AndStoresNothing()
    {
        var error = new Error(ErrorCode.GitFailed, "git log failed.");
        git.Failure = error;
        store.Seed(Sha(9));

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(error, recorded.Error);
        Assert.Empty(store.Added);
    }

    // SPEC.md §7.1 (owner decision 2026-11-26): a repository with no commit has nothing to record; sync succeeds quietly.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR01_NoCommitYet_RecordsNothingQuietly(bool databaseEmpty)
    {
        git.Failure = new Error(ErrorCode.GitFailed, "fatal: your current branch does not have any commits yet");
        git.HasHead = false;
        if (!databaseEmpty)
        {
            store.Seed(Sha(9));
        }

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(0, recorded.Value);
        Assert.Empty(store.Added);
        Assert.Empty(log.Warnings);
    }

    // SPEC.md §7.18 (owner decision P2-12 (c)): the commits since the instant, recorded oldest first like post-commit
    // would have; one already stored is not recorded again.
    [Fact]
    public async Task FR23_RecordSince_RecordsTheCommitsSinceTheInstant_OldestFirst()
    {
        git.History = History(5);
        store.Seed(Sha(1));
        var since = At.AddDays(-30);

        var recorded = await recorder.RecordSinceAsync(since, Token);

        Assert.Equal(4, recorded.Value);
        Assert.Equal([Sha(4), Sha(3), Sha(2), Sha(0)], store.Added.Select(commit => commit.Sha));
        Assert.Equal(("HEAD", since), Assert.Single(git.SinceRequests));
    }

    [Fact]
    public async Task FR23_RecordSince_NoCommitYet_RecordsNothingQuietly()
    {
        git.Failure = new Error(ErrorCode.GitFailed, "fatal: your current branch does not have any commits yet");
        git.HasHead = false;

        var recorded = await recorder.RecordSinceAsync(At, Token);

        Assert.Equal(0, recorded.Value);
    }

    [Fact]
    public async Task FR23_RecordSince_GitFails_ReturnsItsError()
    {
        var error = new Error(ErrorCode.GitFailed, "git log failed.");
        git.Failure = error;

        var recorded = await recorder.RecordSinceAsync(At, Token);

        Assert.Equal(error, recorded.Error);
    }

    [Fact]
    public async Task DatabaseBusy_ReturnsDatabaseBusy()
    {
        git.History = History(3);
        store.Busy = true;

        var recorded = await recorder.RecordSinceStoredAsync(Token);

        Assert.Equal(ErrorCode.DatabaseBusy, recorded.Error.Code);
    }

    private static string Sha(int index) => index.ToString("x40", CultureInfo.InvariantCulture);

    private static Commit Commit(int index, string? patch) =>
        new(Sha(index), patch is null ? null : patch.GetHashCode(StringComparison.Ordinal).ToString("x40", CultureInfo.InvariantCulture), At, "Dev", "m", []);

    private static List<Commit> History(int count) => [.. Enumerable.Range(0, count).Select(index => Commit(index, $"patch-{index}"))];

    /// <summary>A repository whose history from HEAD is <see cref="History"/>, newest first.</summary>
    private sealed class HistoryGitClient : IGitClient
    {
        public IReadOnlyList<Commit> History { get; set; } = [];

        public Error? Failure { get; set; }

        public List<(string Revision, int MaxCount)> Requests { get; } = [];

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken)
        {
            Requests.Add((revision, maxCount));
            return Task.FromResult(Failure is { } error
                ? Result<IReadOnlyList<Commit>>.Failure(error)
                : Result<IReadOnlyList<Commit>>.Success([.. History.Take(maxCount)]));
        }

        public List<(string Revision, DateTimeOffset Since)> SinceRequests { get; } = [];

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken)
        {
            SinceRequests.Add((revision, since));
            return Task.FromResult(Failure is { } error
                ? Result<IReadOnlyList<Commit>>.Failure(error)
                : Result<IReadOnlyList<Commit>>.Success(History));
        }

        public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Commit capture does not read files.");

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Commit capture does not diff.");

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Commit capture does not diff.");

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Commit capture does not look for hooks.");

        public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Commit capture does not ask for git's version.");

        public bool HasHead { get; set; } = true;

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => Task.FromResult(Result<bool>.Success(HasHead));

        public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used here.");
    }

    /// <summary>An in-memory commits table with the store's de-duplication by sha and by patch id.</summary>
    private sealed class MemoryCommitStore : ICommitStore
    {
        private static readonly Error BusyError = new(ErrorCode.DatabaseBusy, "locked");

        private readonly List<(string Sha, string? PatchId)> rows = [];

        public List<NewCommit> Added { get; } = [];

        public bool Busy { get; set; }

        public IEnumerable<string> Stored => rows.Select(row => row.Sha);

        public void Seed(string sha) => rows.Add((sha, null));

        public Task<Result<bool>> AddAsync(NewCommit commit, CancellationToken cancellationToken)
        {
            if (Busy)
            {
                return Task.FromResult(Result<bool>.Failure(BusyError));
            }

            if (rows.Any(row => row.Sha == commit.Sha || (commit.PatchId is not null && row.PatchId == commit.PatchId)))
            {
                return Task.FromResult(Result<bool>.Success(false));
            }

            rows.Add((commit.Sha, commit.PatchId));
            Added.Add(commit);
            return Task.FromResult(Result<bool>.Success(true));
        }

        public Task<Result<Commit?>> GetAsync(string sha, CancellationToken cancellationToken) =>
            Task.FromResult(Busy
                ? Result<Commit?>.Failure(BusyError)
                : Result<Commit?>.Success(rows.Any(row => row.Sha == sha) ? new Commit(sha, null, At, "Dev", "m", []) : null));

        public Task<Result<long>> GetCountAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Busy ? Result<long>.Failure(BusyError) : Result<long>.Success(rows.Count));
    }
}

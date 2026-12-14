using Tenet.Capture.Commits;
using Tenet.Capture.Tests.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Capture.Tests.Commits;

// Commit capture (SPEC.md §7.1 commits): post-commit records HEAD's sha, patch id, time, author, message and files.
public sealed class CommitRecorderTests
{
    private const string Sha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string PatchId = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567";
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 30, 0, TimeSpan.Zero);

    // Built from parts so no secret-looking literal sits in the source.
    private static readonly string AwsKey = "AKIA" + new string('Q', 16);

    private readonly FakeGitClient git = new();
    private readonly FakeCommitStore store = new();
    private readonly RecordingLogger<CommitRecorder> logger = new();
    private readonly CommitRecorder recorder;

    public CommitRecorderTests() =>
        recorder = new CommitRecorder(git, Redactor.Create([]).Value, store, logger);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RecordHead_StoresHeadsShaPatchIdTimeAuthorMessageAndFiles()
    {
        git.Log = Success(new Commit(Sha, PatchId, At, "Dev", "Move query to repository", ["src/a.ts", "src/b.ts"]));

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.True(recorded.IsSuccess);
        Assert.True(recorded.Value);
        Assert.Equal(("HEAD", 1), Assert.Single(git.Requests));
        var stored = Assert.Single(store.Added);
        Assert.Equal((Sha, PatchId, At, "Dev", "Move query to repository"),
            (stored.Sha, stored.PatchId, stored.Timestamp, stored.Author.Value, stored.Message.Value));
        Assert.Equal(["src/a.ts", "src/b.ts"], stored.Files.Select(file => file.Value));
    }

    // R-SEC-1: author, message and file names are free text from the repository and are redacted before storage.
    [Fact]
    public async Task RecordHead_RedactsAuthorMessageAndFileNames()
    {
        git.Log = Success(new Commit(
            Sha, PatchId, At, "Dev " + AwsKey, "key " + AwsKey, ["config/" + AwsKey + ".txt"]));

        await recorder.RecordHeadAsync(Token);

        var stored = Assert.Single(store.Added);
        string[] texts = [stored.Author.Value, stored.Message.Value, .. stored.Files.Select(file => file.Value)];
        Assert.All(texts, text =>
        {
            Assert.DoesNotContain(AwsKey, text, StringComparison.Ordinal);
            Assert.Contains("[REDACTED:", text, StringComparison.Ordinal);
        });
    }

    // ARCHITECTURE.md §5: a merge or empty commit has no patch id and is stored without one.
    [Fact]
    public async Task RecordHead_ACommitWithoutAPatchId_IsStoredWithoutOne()
    {
        git.Log = Success(new Commit(Sha, null, At, "Dev", "Merge branch 'side'", []));

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.True(recorded.Value);
        Assert.Null(Assert.Single(store.Added).PatchId);
    }

    // SPEC.md §7.1 (owner decision 2026-12-08): a commit whose patch is over git's output limit is stored without a
    // patch id, de-duplicated by its sha only, and the log says so.
    [Fact]
    public async Task RecordHead_ACommitWhosePatchIsTooLarge_IsStoredWithoutAPatchIdAndLogged()
    {
        git.Log = Success(new Commit(Sha, null, At, "Dev", "Vendor a large file", ["vendor/big.bin"]) { PatchTooLarge = true });

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.True(recorded.Value);
        Assert.Null(Assert.Single(store.Added).PatchId);
        Assert.Contains(logger.Warnings, warning => warning.Contains(Sha, StringComparison.Ordinal) && warning.Contains("patch", StringComparison.Ordinal));
    }

    // SPEC.md §7.1: a patch id (or sha) already present is not recorded again; the store reports that as false.
    [Fact]
    public async Task RecordHead_ACommitAlreadyRecorded_ReturnsFalse()
    {
        git.Log = Success(new Commit(Sha, PatchId, At, "Dev", "Amended", []));
        store.Answer = Result<bool>.Success(false);

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.True(recorded.IsSuccess);
        Assert.False(recorded.Value);
    }

    [Fact]
    public async Task RecordHead_GitFails_ReturnsItsErrorAndStoresNothing()
    {
        var error = new Error(ErrorCode.GitFailed, "git log failed.");
        git.Log = Result<IReadOnlyList<Commit>>.Failure(error);

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.False(recorded.IsSuccess);
        Assert.Equal(error, recorded.Error);
        Assert.Empty(store.Added);
    }

    [Fact]
    public async Task RecordHead_GitFindsNoCommit_IsGitFailedAndStoresNothing()
    {
        git.Log = Result<IReadOnlyList<Commit>>.Success([]);

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.False(recorded.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, recorded.Error.Code);
        Assert.Empty(store.Added);
    }

    // SPEC.md §7.1 (owner decision 2026-11-26): post-commit in a repository with no commit records nothing, quietly.
    [Fact]
    public async Task RecordHead_NoCommitYet_RecordsNothingQuietly()
    {
        git.Log = Result<IReadOnlyList<Commit>>.Failure(new Error(ErrorCode.GitFailed, "fatal: bad revision 'HEAD'"));
        git.HasHead = false;

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.True(recorded.IsSuccess);
        Assert.False(recorded.Value);
        Assert.Empty(store.Added);
    }

    // SPEC.md §6: a locked database is the expected failure DatabaseBusy; the hook then fails open (§5.7).
    [Fact]
    public async Task RecordHead_DatabaseBusy_ReturnsDatabaseBusy()
    {
        git.Log = Success(new Commit(Sha, PatchId, At, "Dev", "Message", []));
        store.Answer = Result<bool>.Failure(new Error(ErrorCode.DatabaseBusy, "locked"));

        var recorded = await recorder.RecordHeadAsync(Token);

        Assert.False(recorded.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseBusy, recorded.Error.Code);
    }

    private static Result<IReadOnlyList<Commit>> Success(Commit commit) => Result<IReadOnlyList<Commit>>.Success([commit]);

    private sealed class FakeGitClient : IGitClient
    {
        public Result<IReadOnlyList<Commit>> Log { get; set; } = Result<IReadOnlyList<Commit>>.Success([]);

        public List<(string Revision, int MaxCount)> Requests { get; } = [];

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken)
        {
            Requests.Add((revision, maxCount));
            return Task.FromResult(Log);
        }

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The recorder reads commits by date only for tenet sync --history.");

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

    private sealed class FakeCommitStore : ICommitStore
    {
        public Result<bool> Answer { get; set; } = Result<bool>.Success(true);

        public List<NewCommit> Added { get; } = [];

        public Task<Result<bool>> AddAsync(NewCommit commit, CancellationToken cancellationToken)
        {
            Added.Add(commit);
            return Task.FromResult(Answer);
        }

        public Task<Result<Commit?>> GetAsync(string sha, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Recording HEAD does not read commits.");

        public Task<Result<long>> GetCountAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Recording HEAD does not count commits.");
    }
}

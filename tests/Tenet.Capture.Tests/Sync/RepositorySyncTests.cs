using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Commits;
using Tenet.Capture.Ingest;
using Tenet.Capture.Tests.Ingest;
using Tenet.Capture.History;
using Tenet.Capture.Sync;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using static Tenet.Capture.Tests.Ingest.TranscriptLines;

namespace Tenet.Capture.Tests.Sync;

// Plain `tenet sync` (SPEC.md §2): reads all unread transcript lines of the stored sessions and the unrecorded commits
// (§7.1), against a real temp-file database and transcripts.
public sealed class RepositorySyncTests : IAsyncLifetime
{
    private const string OtherSession = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    private const string HeadSha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private readonly OneCommitGit git = new();
    private IngestWorkspace workspace = null!;

    private static CancellationToken Token => IngestWorkspace.Token;

    public async ValueTask InitializeAsync() => workspace = await IngestWorkspace.CreateAsync();

    public ValueTask DisposeAsync()
    {
        workspace.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR01_Sync_ReadsEveryStoredSessionsNewLines_AndRecordsTheNewCommits()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        var otherTranscript = Path.Combine(Path.GetDirectoryName(workspace.TranscriptPath)!, OtherSession + ".jsonl");
        await File.WriteAllBytesAsync(otherTranscript, Bytes(User("Use const."), User("Thanks.", 1)), Token);
        await Sessions.AddAsync(
            new NewSession(OtherSession, AiTool.ClaudeCode, workspace.Redactor.Redact("m"), otherTranscript, Now), Token);

        var report = await CreateSync().RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(new SyncReport(2, 1), report.Value);
        Assert.Single(await workspace.EventsAsync());
        Assert.Equal(2, (await new SqliteEventStore(workspace.Connections).ListBySessionAsync(OtherSession, Token)).Value.Count);
        Assert.NotNull((await new SqliteCommitStore(workspace.Connections).GetAsync(HeadSha, Token)).Value);
    }

    // SPEC.md §7.1 step 4 (owner decision 2026-12-08): sync repeats batches of at most the per-call limit to the end.
    [Fact]
    public async Task FR01_Sync_ReadsALargeTranscriptInBatches_ToTheEnd()
    {
        var lines = Enumerable.Range(1, 5).Select(i => User("line " + i, i)).ToArray();
        await workspace.WriteTranscriptAsync(Bytes(lines));
        var parser = new ClaudeCodeTranscriptParser(ClaudeCodeTranscriptParser.MaxLineBytes, maxBytesPerCall: 1);

        var report = await CreateSync(parser: parser).RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(new SyncReport(1, 1), report.Value);
        Assert.Equal(5, (await workspace.EventsAsync()).Count);
        Assert.Equal(Bytes(lines).Length, await workspace.ReadOffsetAsync());
    }

    [Fact]
    public async Task FR01_SyncAgain_StoresNothingNew()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        await CreateSync().RunAsync(workspace.RepoRoot, Token);

        var again = await CreateSync().RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(new SyncReport(0, 0), again.Value);
        Assert.Single(await workspace.EventsAsync());
    }

    // SPEC.md §7.9 step 3: the newest main-thread model on lines read in any call overrides the stored model; the
    // session's status is kept.
    [Fact]
    public async Task FR13_Sync_StoresTheNewestModelOfTheLinesItRead_AndKeepsTheStatus()
    {
        await workspace.WriteTranscriptAsync(Bytes(Edit(Path.Combine(workspace.RepoRoot, "a.ts"), "var a;", "let a;")));

        await CreateSync().RunAsync(workspace.RepoRoot, Token);

        var session = (await Sessions.GetAsync(IngestWorkspace.SessionId, Token)).Value!;
        Assert.Equal((Model, SessionStatus.Active), (session.Model, session.Status));
    }

    [Fact]
    public async Task GitFails_IsItsError_AfterTheTranscriptsWereRead()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        git.Failure = new Error(ErrorCode.GitFailed, "git log failed.");

        var report = await CreateSync().RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(ErrorCode.GitFailed, report.Error.Code);
        Assert.Single(await workspace.EventsAsync());
    }

    // SPEC.md §7.1 (defence in depth, owner decision 2026-11-26): a stored transcript path is data from the database, which
    // a repository could have planted, so sync reopens it only under the Claude Code projects folder. Any other path is
    // skipped and logged, never opened: not even noted as missing.
    [Theory]
    [InlineData("outside")]
    [InlineData("escape")]
    [InlineData("claude-folder")]
    [InlineData("projects-sibling")]
    public async Task RSec9_Sync_OpensNoTranscriptOutsideTheClaudeProjectsFolder_AndLogsIt(string where)
    {
        var projects = Path.Combine(workspace.ClaudeFolder, "projects");
        var (written, stored) = where switch
        {
            "outside" => Same(Path.Combine(Path.GetDirectoryName(workspace.ClaudeFolder)!, "secrets", OtherSession + ".jsonl")),
            "escape" => (Path.Combine(Path.GetDirectoryName(workspace.ClaudeFolder)!, "secrets", OtherSession + ".jsonl"),
                projects + Path.DirectorySeparatorChar + Path.Combine("repo", "..", "..", "..", "secrets", OtherSession + ".jsonl")),
            "claude-folder" => Same(Path.Combine(workspace.ClaudeFolder, OtherSession + ".jsonl")),
            "projects-sibling" => Same(Path.Combine(workspace.ClaudeFolder, "projects-old", OtherSession + ".jsonl")),
            _ => throw new ArgumentOutOfRangeException(nameof(where)),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(written)!);
        await File.WriteAllBytesAsync(written, Bytes(User("Never use var.")), Token);
        await Sessions.AddAsync(new NewSession(OtherSession, AiTool.ClaudeCode, workspace.Redactor.Redact("m"), stored, Now), Token);
        var log = new RecordingLogger<RepositorySync>();

        var report = await CreateSync(log).RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(new SyncReport(0, 1), report.Value);
        Assert.Empty((await new SqliteEventStore(workspace.Connections).ListBySessionAsync(OtherSession, Token)).Value);
        Assert.Contains(log.Warnings, warning => warning.Contains(OtherSession, StringComparison.Ordinal)
            && warning.Contains("Claude Code projects folder", StringComparison.Ordinal));
        Assert.DoesNotContain(workspace.Log.Warnings, warning => warning.Contains(OtherSession, StringComparison.Ordinal));
    }

    // Windows and macOS paths ignore letter case, so there a stored path that spells the projects folder in other letters
    // is the same folder.
    [Fact]
    public async Task RSec9_Sync_ComparesThePathInTheLetterCaseOfTheFileSystem()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        var otherCase = Path.Combine(workspace.ClaudeFolder.ToUpperInvariant(), "PROJECTS", "repo", OtherSession + ".jsonl");
        await File.WriteAllBytesAsync(Path.Combine(workspace.ClaudeFolder, "projects", "repo", OtherSession + ".jsonl"), Bytes(User("Use const.")), Token);
        await Sessions.AddAsync(new NewSession(OtherSession, AiTool.ClaudeCode, workspace.Redactor.Redact("m"), otherCase, Now), Token);

        var report = await CreateSync().RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? 2 : 1, report.Value.SessionsRead);
    }

    // A verbatim \\?\ CLAUDE_CONFIG_DIR is not normalised by GetFullPath, so a "." or ".." segment stays in the stored
    // path; any such segment is refused (T1.13 re-review).
    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    public async Task RSec9_Sync_RefusesADotSegment_UnderAVerbatimClaudeFolder(string segment)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), @"Verbatim \\?\ paths are Windows paths.");
        var verbatim = @"\\?\" + workspace.ClaudeFolder;
        var stored = segment == ".."
            ? Path.Combine(verbatim, "projects", "repo", "..", "..", "..", "secrets", OtherSession + ".jsonl")
            : Path.Combine(verbatim, "projects", ".", "repo", OtherSession + ".jsonl");
        var written = Path.GetFullPath(stored[4..]);
        Directory.CreateDirectory(Path.GetDirectoryName(written)!);
        await File.WriteAllBytesAsync(written, Bytes(User("Never use var.")), Token);
        await Sessions.AddAsync(new NewSession(OtherSession, AiTool.ClaudeCode, workspace.Redactor.Redact("m"), stored, Now), Token);
        var log = new RecordingLogger<RepositorySync>();

        var report = await CreateSync(log, new ClaudeHome(verbatim, null)).RunAsync(workspace.RepoRoot, Token);

        Assert.Empty((await new SqliteEventStore(workspace.Connections).ListBySessionAsync(OtherSession, Token)).Value);
        Assert.Contains(log.Warnings, warning => warning.Contains(OtherSession, StringComparison.Ordinal));
        Assert.DoesNotContain(workspace.Log.Warnings, warning => warning.Contains(OtherSession, StringComparison.Ordinal));
        Assert.True(report.IsSuccess);
    }

    // With no known Claude Code folder (no CLAUDE_CONFIG_DIR and no home folder), no stored transcript is opened.
    [Fact]
    public async Task RSec9_Sync_WithoutAClaudeFolder_OpensNoTranscript()
    {
        await workspace.WriteTranscriptAsync(Bytes(User("Never use var.")));
        var log = new RecordingLogger<RepositorySync>();

        var report = await CreateSync(log, new ClaudeHome(null, null)).RunAsync(workspace.RepoRoot, Token);

        Assert.Equal(new SyncReport(0, 1), report.Value);
        Assert.Empty(await workspace.EventsAsync());
        Assert.Single(log.Warnings);
    }

    // SPEC.md §7.18 step 1 (owner decision P2-12a (2)): `--history` first does a normal sync, which reads the stored
    // sessions' new lines as live, then imports the repository's other transcripts as history and records the commits of
    // the history window.
    [Fact]
    public async Task FR23_SyncWithHistory_ReadsStoredSessionsAsLive_ThenImportsTheOtherTranscriptsAsHistory()
    {
        await workspace.WriteTranscriptAsync(Bytes(Edit(Path.Combine(workspace.RepoRoot, "a.ts"), "var a;", "let a;")));
        await WriteHistoryTranscriptAsync();

        var report = await CreateSync().RunAsync(workspace.RepoRoot, withHistory: true, Token);

        Assert.Equal(new SyncReport(1, 1) { History = new HistoryReport(1, 0) }, report.Value);
        Assert.Equal(AiEditSource.Live, Assert.Single(await workspace.AiEditsAsync()).Source);
        var imported = (await new SqliteAiEditStore(workspace.Connections).ListBySessionAsync(OtherSession, Token)).Value;
        Assert.Equal(AiEditSource.History, Assert.Single(imported).Source);
    }

    [Fact]
    public async Task FR23_PlainSync_ImportsNoHistory()
    {
        await WriteHistoryTranscriptAsync();

        var report = await CreateSync().RunAsync(workspace.RepoRoot, withHistory: false, Token);

        Assert.Null(report.Value.History);
        Assert.Null((await Sessions.GetAsync(OtherSession, Token)).Value);
    }

    // A transcript of this repository that no hook has seen, in the projects folder named after the repository's path.
    private async Task WriteHistoryTranscriptAsync()
    {
        var encoded = System.Text.RegularExpressions.Regex.Replace(workspace.RepoRoot, "[^A-Za-z0-9]", "-");
        var folder = Directory.CreateDirectory(Path.Combine(workspace.ClaudeFolder, "projects", encoded)).FullName;
        var cwd = "{\"type\":\"mode\",\"cwd\":\"" + System.Text.Json.JsonEncodedText.Encode(workspace.RepoRoot) + "\"}\n";
        await File.WriteAllBytesAsync(
            Path.Combine(folder, OtherSession + ".jsonl"), Bytes(cwd, Edit(Path.Combine(workspace.RepoRoot, "b.ts"), "var b;", "let b;")), Token);
    }

    private static (string Written, string Stored) Same(string path) => (path, path);

    private SqliteSessionStore Sessions => new(workspace.Connections);

    private RepositorySync CreateSync(
        RecordingLogger<RepositorySync>? log = null, IClaudeHome? claudeHome = null, ClaudeCodeTranscriptParser? parser = null)
    {
        var clock = new FixedClock();
        var home = claudeHome ?? new ClaudeHome(workspace.ClaudeFolder, null);
        var reader = new SessionReader(Sessions, workspace.CreateIngest(parser: parser), workspace.Redactor, clock);
        var commits = new CommitRecorder(git, workspace.Redactor, new SqliteCommitStore(workspace.Connections), new RecordingLogger<CommitRecorder>());
        var history = new HistoryImporter(
            Sessions, reader, new HistoryTranscripts(home, new RecordingLogger<HistoryTranscripts>()), commits, workspace.Redactor, clock, 30);
        return new(Sessions, reader, commits, home, history, log ?? new RecordingLogger<RepositorySync>());
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    /// <summary>A repository with one commit.</summary>
    private sealed class OneCommitGit : IGitClient
    {
        public Error? Failure { get; set; }

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) =>
            Task.FromResult(Failure is { } error
                ? Result<IReadOnlyList<Commit>>.Failure(error)
                : Result<IReadOnlyList<Commit>>.Success([new Commit(HeadSha, null, Now, "Dev", "first", ["a.ts"])]));

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken) =>
            LogAsync(revision, 1, cancellationToken);

        public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sync does not read files.");

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sync does not diff.");

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sync does not diff.");

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sync does not look for hooks.");

        public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sync does not ask for git's version.");

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => Task.FromResult(Result<bool>.Success(true));

        public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used here.");
    }
}

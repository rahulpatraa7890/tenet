using System.Text;
using System.Text.RegularExpressions;
using Tenet.Capture.Commits;
using Tenet.Capture.History;
using Tenet.Capture.Sync;
using Tenet.Capture.Tests.Ingest;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Capture.Tests.History;

// `tenet sync --history` (SPEC.md §7.18, FR-23; owner decisions P2-12 and P2-12a): the Claude Code transcripts that already
// exist for this repository, found under a fixture Claude folder (R-TEST-4), and the commits of the last
// learning.history_days days. A repository and the transcript folders are untrusted data (R-SEC-9).
public sealed partial class HistoryImporterTests : IAsyncLifetime
{
    private const string SessionId = "5f1d7c2a-0b3e-4a6f-9c8d-1e2f3a4b5c6d";
    private const int HistoryDays = 30;
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly SinceGit git = new();
    private readonly RecordingLogger<HistoryTranscripts> transcriptLog = new();
    private IngestWorkspace workspace = null!;

    private static CancellationToken Token => IngestWorkspace.Token;

    public async ValueTask InitializeAsync() => workspace = await IngestWorkspace.CreateAsync(registerSession: false);

    public ValueTask DisposeAsync()
    {
        workspace.Dispose();
        return ValueTask.CompletedTask;
    }

    private string Projects => Path.Combine(workspace.ClaudeFolder, "projects");

    private string EncodedRoot => NotAlphanumeric().Replace(workspace.RepoRoot, "-");

    // P2-12a: a real transcript starts with bookkeeping lines that carry no cwd; the first cwd (here on line 4) decides.
    [Fact]
    public async Task FR23_Import_ReadsATranscriptWhoseCwdIsBehindBookkeepingLines_AndStoresItsEditsAsHistory()
    {
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(new HistoryReport(1, 1), report.Value);
        var session = (await Sessions.GetAsync(SessionId, Token)).Value!;
        Assert.Equal((AiTool.ClaudeCode, "claude-haiku-5-5"), (session.Tool, session.Model));
        var edit = Assert.Single((await new SqliteAiEditStore(workspace.Connections).ListBySessionAsync(SessionId, Token)).Value);
        Assert.Equal((AiEditSource.History, "src/one.ts"), (edit.Source, edit.File));
        Assert.Equal(2, (await new SqliteEventStore(workspace.Connections).ListBySessionAsync(SessionId, Token)).Value.Count);
    }

    // P2-12b: a session the import registers is ended (at the import time) and starts at the transcript's first timestamp.
    [Fact]
    public async Task FR23_Import_StoresTheSessionEnded_StartingAtTheTranscriptsFirstTimestamp()
    {
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");

        await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        var session = (await Sessions.GetAsync(SessionId, Token)).Value!;
        Assert.Equal(SessionStatus.Ended, session.Status);
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero), session.StartedAt);
        Assert.Equal(Now, session.EndedAt);
    }

    // P2-12b (owner, T2.9 review): a first timestamp later than the import time is replaced by the import time, so a
    // session never starts after it ended.
    [Fact]
    public async Task FR23_Import_ClampsAFutureFirstTimestamp_ToTheImportTime()
    {
        WriteFixture(EncodedRoot, "history-future-timestamp.jsonl");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.SessionsImported);
        var session = (await Sessions.GetAsync(SessionId, Token)).Value!;
        Assert.Equal((Now, Now, SessionStatus.Ended), (session.StartedAt, session.EndedAt, session.Status));
    }

    // P2-12b: with no timestamp up to the cwd line, the session starts at the import time.
    [Fact]
    public async Task FR23_Import_WithNoTimestamp_StartsTheSessionAtTheImportTime()
    {
        WriteTranscript(EncodedRoot, CwdLine(workspace.RepoRoot));

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.SessionsImported);
        var session = (await Sessions.GetAsync(SessionId, Token)).Value!;
        Assert.Equal((Now, SessionStatus.Ended), (session.StartedAt, session.Status));
    }

    // R-SEC-9: a hostile cwd (a NUL character, or longer than any path) cannot be resolved; the transcript is skipped and
    // logged without the cwd, and the import goes on.
    [Theory]
    [InlineData("nul")]
    [InlineData("long")]
    public async Task RSec9_Import_SkipsATranscriptWithAnUnresolvableCwd_WithoutEchoingIt(string kind)
    {
        var marker = "hostile" + new string('x', kind == "long" ? 40_000 : 8);
        // The long one lies outside the root, so it is refused whether or not this system can resolve it.
        var cwd = kind == "nul" ? workspace.RepoRoot + "\0" + marker : Path.GetPathRoot(workspace.RepoRoot) + marker;
        WriteTranscript(EncodedRoot, CwdLine(cwd));
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl", "0a000000-0000-4000-8000-000000000001");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.True(report.IsSuccess);
        Assert.Null((await Sessions.GetAsync(SessionId, Token)).Value);
        Assert.Equal(1, report.Value.SessionsImported);
        if (kind == "nul")
        {
            Assert.Contains(transcriptLog.Warnings, warning => warning.Contains(SessionId, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(transcriptLog.Entries, entry => entry.Message.Contains("hostile", StringComparison.Ordinal));
    }

    // A folder whose path only begins with the root's path, such as <root>2, is not inside the root.
    [Fact]
    public async Task RSec9_Import_SkipsACwdThatOnlySharesThePrefixOfTheRoot()
    {
        var path = WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        ReplaceCwd(path, workspace.RepoRoot + "2");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(0, report.Value.SessionsImported);
    }

    // The real recorded transcript of T0.9 has its first cwd on line 7.
    [Fact]
    public async Task FR23_Import_ReadsTheRealRecordedTranscript()
    {
        WriteFixture(EncodedRoot, "var-to-let-correction.jsonl", "8506cba0-dc2b-4887-9581-6f49ac931a35");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.SessionsImported);
        var edits = (await new SqliteAiEditStore(workspace.Connections).ListBySessionAsync("8506cba0-dc2b-4887-9581-6f49ac931a35", Token)).Value;
        Assert.Equal(2, edits.Count);
        Assert.All(edits, edit => Assert.Equal(AiEditSource.History, edit.Source));
    }

    [Fact]
    public async Task FR23_ImportAgain_StoresNothingNew()
    {
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        var again = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(new HistoryReport(0, 0), again.Value);
        Assert.Single((await new SqliteAiEditStore(workspace.Connections).ListBySessionAsync(SessionId, Token)).Value);
    }

    // P2-12a (2): a session already stored is brought up to date by the normal sync and keeps live; the import leaves it.
    [Fact]
    public async Task FR23_Import_LeavesASessionThatIsAlreadyStored()
    {
        var path = WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        await Sessions.AddAsync(new NewSession(SessionId, AiTool.ClaudeCode, workspace.Redactor.Redact("m"), path, Now), Token);

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(0, report.Value.SessionsImported);
        Assert.Empty((await new SqliteAiEditStore(workspace.Connections).ListBySessionAsync(SessionId, Token)).Value);
    }

    // P2-12a, R-SEC-16: at most 64 lines are read for the cwd; one first seen on line 65 is not looked for.
    [Fact]
    public async Task FR23_Import_SkipsATranscriptWithNoCwdInItsFirst64Lines_AndLogsIt()
    {
        WriteFixture(EncodedRoot, "history-no-cwd-in-64-lines.jsonl");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(0, report.Value.SessionsImported);
        Assert.Null((await Sessions.GetAsync(SessionId, Token)).Value);
        Assert.Contains(transcriptLog.Warnings, warning => warning.Contains(SessionId, StringComparison.Ordinal)
            && warning.Contains("cwd", StringComparison.Ordinal));
    }

    // SPEC.md §7.18: "repo-old" encodes to the repository's folder name plus "-old", so its folder matches by name; its
    // cwd is outside the repository, so it is skipped.
    [Fact]
    public async Task FR23_Import_SkipsTheTranscriptOfASiblingFolder()
    {
        WriteFixture(EncodedRoot + "-old", "history-sibling-repo-old.jsonl");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(new HistoryReport(0, 1), report.Value);
        Assert.Null((await Sessions.GetAsync(SessionId, Token)).Value);
    }

    // A folder inside the repository is the repository's too (SPEC.md §7.18).
    [Fact]
    public async Task FR23_Import_ReadsATranscriptStartedInAFolderInsideTheRepository()
    {
        var path = WriteFixture(EncodedRoot + "-src", "history-cwd-on-line-4.jsonl");
        ReplaceCwd(path, Path.Combine(workspace.RepoRoot, "src"));

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.SessionsImported);
    }

    // P2-12 (a): the cwd check ignores letter case on Windows and macOS, and only there.
    [Fact]
    public async Task FR23_Import_ComparesTheCwdInTheLetterCaseRulesOfTheSystem()
    {
        var path = WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        ReplaceCwd(path, workspace.RepoRoot.ToUpperInvariant());

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? 1 : 0, report.Value.SessionsImported);
    }

    // P2-12 (a): a folder whose name only begins like the encoded root, without the "-" that follows a path segment, is
    // another folder, and none of its files is opened.
    [Fact]
    public async Task FR23_Import_IgnoresAFolderThatOnlySharesThePrefixOfTheEncodedRoot()
    {
        var path = WriteFixture(EncodedRoot + "x", "history-cwd-on-line-4.jsonl");
        ReplaceCwd(path, workspace.RepoRoot);

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(0, report.Value.SessionsImported);
    }

    // R-SEC-9: the cwd is data; a relative one, or one that climbs out with "..", names no place inside the repository.
    [Theory]
    [InlineData("relative")]
    [InlineData("climbs-out")]
    public async Task RSec9_Import_SkipsACwdThatIsNotAPlaceInsideTheRepository(string kind)
    {
        var path = WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        ReplaceCwd(path, kind == "relative" ? "repo" : Path.Combine(workspace.RepoRoot, "..", "elsewhere"));

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(0, report.Value.SessionsImported);
    }

    // A file name that is not a session id cannot become a session key (SPEC.md §6): it is checked before the file is
    // opened, so a transcript with no cwd logs no cwd warning; the one warning never echoes the name.
    [Fact]
    public async Task RSec9_Import_SkipsATranscriptWhoseNameIsNotASessionId_BeforeOpeningIt()
    {
        WriteFixture(EncodedRoot, "history-no-cwd-in-64-lines.jsonl", "NOT-A-SESSION");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.True(report.IsSuccess);
        Assert.Equal(0, report.Value.SessionsImported);
        var warning = Assert.Single(transcriptLog.Warnings);
        Assert.DoesNotContain("NOT-A-SESSION", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("cwd", warning, StringComparison.Ordinal);
    }

    // Only *.jsonl files directly in a matching folder are opened (P2-12a).
    [Fact]
    public async Task FR23_Import_OpensOnlyTranscriptFilesDirectlyInAMatchingFolder()
    {
        var path = WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        File.Move(path, Path.ChangeExtension(path, ".txt"));
        var nested = Directory.CreateDirectory(Path.Combine(Projects, EncodedRoot, SessionId, "subagents")).FullName;
        File.Copy(Path.ChangeExtension(path, ".txt"), Path.Combine(nested, SessionId + ".jsonl"));

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(0, report.Value.SessionsImported);
    }

    // P2-12 (b), R-SEC-16: past the listing limit of the projects folder, the listing stops with a log line.
    [Fact]
    public async Task FR23_Import_StopsListingTheProjectsFolderPastItsLimit_AndLogsIt()
    {
        Directory.CreateDirectory(Path.Combine(Projects, "a-first"));
        Directory.CreateDirectory(Path.Combine(Projects, "b-second"));
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");

        var report = await CreateImporter(maxProjectEntries: 2).ImportAsync(workspace.RepoRoot, Token);

        Assert.True(report.IsSuccess);
        Assert.Contains(transcriptLog.Warnings, warning => warning.Contains("2", StringComparison.Ordinal)
            && warning.Contains("projects", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR23_Import_ListsEveryEntryOfTheProjectsFolderAtItsLimit()
    {
        Directory.CreateDirectory(Path.Combine(Projects, "a-first"));
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");

        var report = await CreateImporter(maxProjectEntries: 3).ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.SessionsImported);
        Assert.Empty(transcriptLog.Warnings);
    }

    // P2-12 (b), R-SEC-16: past the limit of transcript files in one folder, its listing stops with a log line.
    [Fact]
    public async Task FR23_Import_StopsListingAFolderPastItsTranscriptLimit_AndLogsIt()
    {
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl", "0a000000-0000-4000-8000-000000000001");
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl", "0a000000-0000-4000-8000-000000000002");
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl", "0a000000-0000-4000-8000-000000000003");

        var report = await CreateImporter(maxTranscriptsPerFolder: 2).ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(2, report.Value.SessionsImported);
        Assert.Contains(transcriptLog.Warnings, warning => warning.Contains("2", StringComparison.Ordinal)
            && warning.Contains("transcript", StringComparison.Ordinal));
    }

    // SPEC.md §7.1 step 4: a transcript is read in batches of at most the per-call limit, repeated to its end.
    [Fact]
    public async Task FR23_Import_ReadsALargeTranscriptInBatches_ToTheEnd()
    {
        var path = WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        var parser = new Capture.ClaudeCode.ClaudeCodeTranscriptParser(Capture.ClaudeCode.ClaudeCodeTranscriptParser.MaxLineBytes, maxBytesPerCall: 1);

        var report = await CreateImporter(parser: parser).ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.SessionsImported);
        Assert.Equal(new FileInfo(path).Length, (await Sessions.GetAsync(SessionId, Token)).Value!.ReadOffset);
    }

    // With no known Claude Code folder, no transcript is read; the commits are still recorded.
    [Fact]
    public async Task FR23_Import_WithoutAClaudeFolder_ReadsNoTranscript_AndRecordsTheCommits()
    {
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");

        var report = await CreateImporter(claudeHome: new ClaudeHome(null, null)).ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(new HistoryReport(0, 1), report.Value);
    }

    // P2-12 (c): the commits of the last learning.history_days days, from an absolute instant computed from IClock.
    [Fact]
    public async Task FR23_Import_RecordsTheCommitsOfTheLastHistoryDays()
    {
        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(1, report.Value.CommitsRecorded);
        Assert.Equal(("HEAD", Now.AddDays(-HistoryDays)), Assert.Single(git.SinceRequests));
    }

    [Fact]
    public async Task FR23_Import_GitFails_IsItsError_AfterTheTranscriptsWereRead()
    {
        WriteFixture(EncodedRoot, "history-cwd-on-line-4.jsonl");
        git.Failure = new Error(ErrorCode.GitFailed, "git log failed.");

        var report = await CreateImporter().ImportAsync(workspace.RepoRoot, Token);

        Assert.Equal(ErrorCode.GitFailed, report.Error.Code);
        Assert.NotNull((await Sessions.GetAsync(SessionId, Token)).Value);
    }

    private SqliteSessionStore Sessions => new(workspace.Connections);

    // A transcript of this session made of the given lines.
    private void WriteTranscript(string folder, params string[] lines)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(Projects, folder)).FullName, SessionId + ".jsonl");
        File.WriteAllText(path, string.Concat(lines), new UTF8Encoding(false));
    }

    private static string CwdLine(string cwd) =>
        "{\"type\":\"user\",\"cwd\":\"" + System.Text.Json.JsonEncodedText.Encode(cwd) + "\"}\n";

    private string WriteFixture(string folder, string fixture, string sessionId = SessionId)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(Projects, folder)).FullName, sessionId + ".jsonl");
        File.WriteAllText(path, ClaudeCodeTranscriptFixtures.ReadMovedTo(fixture, workspace.RepoRoot));
        return path;
    }

    // Every cwd in the transcript becomes `cwd`.
    private static void ReplaceCwd(string path, string cwd)
    {
        var encoded = System.Text.Json.JsonEncodedText.Encode(cwd, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
        var text = CwdMember().Replace(File.ReadAllText(path), "\"cwd\":\"" + encoded.ToString().Replace("$", "$$", StringComparison.Ordinal) + "\"");
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private HistoryImporter CreateImporter(
        IClaudeHome? claudeHome = null,
        int maxProjectEntries = HistoryTranscripts.MaxProjectEntries,
        int maxTranscriptsPerFolder = HistoryTranscripts.MaxTranscriptsPerFolder,
        Capture.ClaudeCode.ClaudeCodeTranscriptParser? parser = null)
    {
        var clock = new FixedClock();
        return new HistoryImporter(
            Sessions,
            new SessionReader(Sessions, workspace.CreateIngest(parser: parser), workspace.Redactor, clock),
            new HistoryTranscripts(claudeHome ?? new ClaudeHome(workspace.ClaudeFolder, null), transcriptLog, maxProjectEntries, maxTranscriptsPerFolder),
            new CommitRecorder(git, workspace.Redactor, new SqliteCommitStore(workspace.Connections), new RecordingLogger<CommitRecorder>()),
            workspace.Redactor,
            clock,
            HistoryDays);
    }

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NotAlphanumeric();

    [GeneratedRegex("\"cwd\":\"(?:[^\"\\\\]|\\\\.)*\"")]
    private static partial Regex CwdMember();

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    /// <summary>A repository with one commit inside the history window.</summary>
    private sealed class SinceGit : IGitClient
    {
        private const string Sha = "c1b2c3d4e5f60718293a4b5c6d7e8f9012345678";

        public Error? Failure { get; set; }

        public List<(string Revision, DateTimeOffset Since)> SinceRequests { get; } = [];

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken)
        {
            SinceRequests.Add((revision, since));
            return Task.FromResult(Failure is { } error
                ? Result<IReadOnlyList<Commit>>.Failure(error)
                : Result<IReadOnlyList<Commit>>.Success([new Commit(Sha, null, Now.AddDays(-1), "Dev", "recent", ["a.ts"])]));
        }

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The history import reads commits by date.");

        public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The history import does not read files.");

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The history import does not diff.");

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The history import does not diff.");

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The history import does not look for hooks.");

        public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The history import does not ask for git's version.");

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => Task.FromResult(Result<bool>.Success(true));

        public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used here.");
    }
}

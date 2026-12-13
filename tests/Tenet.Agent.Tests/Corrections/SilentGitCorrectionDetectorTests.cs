using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Agent.Corrections;
using Tenet.Core.Corrections;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Tests.Corrections;

/// <summary>
/// Silent corrections from commits (SPEC.md §7.2; FR-4; DECISIONS P2-2 … P2-9, P2-28, P2-29), with the stores and git
/// replaced by in-memory fakes. The fixture-repository proof of the FR-4 row is in <c>Tenet.Cli.Tests</c>.
/// </summary>
public sealed class SilentGitCorrectionDetectorTests
{
    private const string S1 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private const string S2 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    private const string Sha1 = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string Sha2 = "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string PatchId = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567";
    private const string File = "src/orders.ts";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeCommits commits = new();
    private readonly FakeAiEdits aiEdits = new();
    private readonly FakeCorrections corrections = new();
    private readonly FakeGit git = new();
    private readonly RecordingFilter filter = new();

    [Fact]
    public async Task FR04_AHumanChangeToAiCode_GivesOneCorrection_WithTheStoredValuesOfP2_29()
    {
        var write = aiEdits.Add(1, S1, 10, 0, File, null, "a();\nb();\nc();\n", T0, model: "model-one");
        var edit = aiEdits.Add(2, S1, 20, 1, File, "b();", "bb();", T0.AddMinutes(1), model: "model-two");
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("a();\nhuman();\nc();\n");

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(1, found.Value);
        var correction = Assert.Single(corrections.Added);
        Assert.Equal(EvidenceRef.ForSilentGit(Sha1, S1, 10, 0, 0), correction.Evidence);
        Assert.Equal("bb();", correction.Before.Value);
        Assert.Equal("human();", correction.After!.Value);
        Assert.Equal("model-two", correction.Model.Value);
        Assert.Equal("typescript", correction.Language.Value);
        Assert.Equal(File, correction.File.Value);
        Assert.Equal(T0.AddMinutes(5), correction.Timestamp);
        Assert.Null(correction.RuleStatement);
        Assert.Equal([(Sha1, Now, (IReadOnlyList<long>)[write.AiEdit.Id, edit.AiEdit.Id])], commits.Scanned, ScanComparer.Instance);
    }

    [Fact]
    public async Task FR04_AnUnchangedCommit_GivesNoCorrection_ButMatchesTheEdits()
    {
        var write = aiEdits.Add(1, S1, 10, 0, File, null, "a();\r\nb();\r\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("a();\nb();\n");

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Empty(corrections.Added);
        Assert.Equal([write.AiEdit.Id], Assert.Single(commits.Scanned).Matched);
    }

    [Fact]
    public async Task EachDifferingHunk_IsOneCandidate_NumberedInDiffOrder()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nb();\nc();\nd();\ne();\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("x();\nb();\nc();\nd();\ny();\n");

        await Detector().DetectAsync(Token);

        Assert.Equal([0, 1], corrections.Added.Select(c => c.Evidence.Hunk!.Value));
        Assert.Equal(["a();", "e();"], corrections.Added.Select(c => c.Before.Value));
        Assert.Equal(["x();", "y();"], corrections.Added.Select(c => c.After!.Value));
    }

    [Fact]
    public async Task TheNoiseFilters_SeeEachHunk_AndADroppedHunkGivesNoCorrection_ButKeepsItsNumber()
    {
        var other = aiEdits.Add(9, S2, 5, 0, "src/other.ts", null, "y();", T0.AddSeconds(-30));
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nb();\nc();\nd();\ne();\nf();\ng();\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        commits.ScannedPatches.Add(PatchId);
        git.Files[(Sha1, File)] = Ok("a();\nx();\nc();\nd();\ne();\ny();\ng();\n");
        filter.Drop = hunk => hunk.CommittedLines is ["x();"];

        await Detector().DetectAsync(Token);

        Assert.Equal(2, filter.Seen.Count);
        Assert.All(filter.Seen, hunk => Assert.True(hunk.PatchAlreadyScanned));
        Assert.All(filter.Seen, hunk => Assert.Equal(File, hunk.File));
        Assert.Equal(["y();"], filter.Seen[0].OtherAiWrittenTexts);
        Assert.Equal(1, Assert.Single(corrections.Added).Evidence.Hunk);
        Assert.Equal([T0.AddMinutes(5)], aiEdits.WrittenAskedBefore);
        Assert.NotEqual(0, other.AiEdit.Id);
    }

    // SPEC.md §7.2 AiAuthoredFilter: not part of this region's chain.
    [Fact]
    public async Task TheRegionsOwnEdits_AreNotInOtherAiWrittenTexts()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nk();\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("b();\nk();\n");

        await Detector().DetectAsync(Token);

        Assert.Empty(Assert.Single(filter.Seen).OtherAiWrittenTexts);
        Assert.False(filter.Seen[0].PatchAlreadyScanned);
    }

    [Fact]
    public async Task FR04_ARegionMostlyRewritten_IsGone_AndGivesNoCorrection()
    {
        var write = aiEdits.Add(1, S1, 10, 0, File, null, "one();\ntwo();\nthree();\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("one();\nx();\ny();\nz();\n");

        await Detector().DetectAsync(Token);

        Assert.Empty(corrections.Added);
        Assert.Equal([write.AiEdit.Id], Assert.Single(commits.Scanned).Matched);
    }

    // DECISIONS P2-29 (e).
    [Theory]
    [InlineData(ErrorCode.GitFailed)]
    [InlineData(ErrorCode.ProcessOutputTooLarge)]
    public async Task AFileGitCannotShow_HasItsRegionsGone_AndTheCommitIsScanned(ErrorCode error)
    {
        var write = aiEdits.Add(1, S1, 10, 0, File, null, "a();\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Result<string>.Failure(new Error(error, "no"));

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Empty(corrections.Added);
        Assert.Equal([write.AiEdit.Id], Assert.Single(commits.Scanned).Matched);
    }

    [Fact]
    public async Task TheCommittedText_IsAskedForWithTheFourMebibyteLimit()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("a();\n");

        await Detector().DetectAsync(Token);

        Assert.Equal([(Sha1, File, 4 * 1024 * 1024)], git.Shown);
    }

    [Theory]
    [InlineData(ErrorCode.Timeout)]
    [InlineData(ErrorCode.ProcessStartFailed)]
    public async Task AGitFailureThatIsNotAboutTheFile_StopsTheRun_AndLeavesTheCommitUnscanned(ErrorCode error)
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Result<string>.Failure(new Error(error, "no"));

        var found = await Detector().DetectAsync(Token);

        Assert.False(found.IsSuccess);
        Assert.Equal(error, found.Error.Code);
        Assert.Empty(commits.Scanned);
    }

    [Fact]
    public async Task AFileWithNoAstGrepLanguage_GivesNoCorrection_ButItsEditsAreMatched()
    {
        var write = aiEdits.Add(1, S1, 10, 0, "notes.txt", null, "a\n", T0);
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), "notes.txt");

        await Detector().DetectAsync(Token);

        Assert.Empty(git.Shown);
        Assert.Empty(corrections.Added);
        Assert.Equal([write.AiEdit.Id], Assert.Single(commits.Scanned).Matched);
    }

    [Fact]
    public async Task EditsFromTwoSessions_FormTheirOwnRegions()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nb();\nc();\n", T0);
        aiEdits.Add(2, S2, 10, 0, File, null, "a();\nbb();\nc();\n", T0.AddMinutes(1));
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("a();\nb();\nc();\n");

        await Detector().DetectAsync(Token);

        var correction = Assert.Single(corrections.Added);
        Assert.Equal(S2, correction.Evidence.SessionId);
        Assert.Equal("bb();", correction.Before.Value);
        Assert.Equal("b();", correction.After!.Value);
    }

    [Fact]
    public async Task OnlyEditsMadeBeforeTheCommit_AreAskedFor()
    {
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("a();\n");

        await Detector().DetectAsync(Token);

        Assert.Equal([(File, T0.AddMinutes(5))], aiEdits.UnmatchedAsked);
    }

    [Fact]
    public async Task ACommitWithNoAiEdits_IsScanned_WithNothingMatched()
    {
        commits.Add(Sha1, PatchId, T0.AddMinutes(5), File);

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Empty(Assert.Single(commits.Scanned).Matched);
        Assert.Empty(git.Shown);
    }

    [Fact]
    public async Task EveryUnscannedCommit_IsProcessed_InTheOrderTheStoreGives_AndTheCountAddsUp()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nk();\n", T0);
        aiEdits.Add(2, S2, 10, 0, "src/b.ts", null, "b();\nk();\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        commits.Add(Sha2, null, T0.AddMinutes(6), "src/b.ts");
        git.Files[(Sha1, File)] = Ok("x();\nk();\n");
        git.Files[(Sha2, "src/b.ts")] = Ok("y();\nk();\n");

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(2, found.Value);
        Assert.Equal([Sha1, Sha2], commits.Scanned.Select(s => s.Sha));
    }

    [Fact]
    public async Task ACorrectionFoundAgain_IsNotCounted()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nk();\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("x();\nk();\n");
        corrections.Answer = Result<bool>.Success(false);

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Single(corrections.Added);
        Assert.Single(commits.Scanned);
    }

    [Fact]
    public async Task ABusyDatabase_StopsTheRun_BeforeTheCommitIsScanned()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nk();\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok("x();\nk();\n");
        corrections.Answer = Result<bool>.Failure(new Error(ErrorCode.DatabaseBusy, "busy"));

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(ErrorCode.DatabaseBusy, found.Error.Code);
        Assert.Empty(commits.Scanned);
    }

    // SPEC.md §7.1 step 6: AI text is stored redacted, so the committed text is redacted before they are compared, and
    // nothing unredacted is stored (R-SEC-1).
    [Fact]
    public async Task TheCommittedText_IsRedactedBeforeItIsComparedAndStored()
    {
        var secret = "AKIA" + new string('Q', 16);
        var redacted = Redactor().Redact($"key = \"{secret}\";").Value;
        aiEdits.Add(1, S1, 10, 0, File, null, $"a();\n{redacted}\nc();\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok($"a();\nkey = \"{secret}\";\nz();\n");

        await Detector().DetectAsync(Token);

        var correction = Assert.Single(corrections.Added);
        Assert.Equal("c();", correction.Before.Value);
        Assert.DoesNotContain(secret, correction.After!.Value, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The AI-written texts are read once per run, up to the last commit, and each commit sees only those before it.
    [Fact]
    public async Task TheAiWrittenTexts_AreReadOncePerRun_AndEachCommitSeesOnlyTextsBeforeIt()
    {
        aiEdits.Add(1, S1, 10, 0, File, null, "a();\nk();\n", T0);
        aiEdits.Add(2, S1, 20, 0, "src/b.ts", null, "b();\nk();\n", T0.AddMinutes(6));
        aiEdits.Add(9, S2, 5, 0, "src/other.ts", null, "late();", T0.AddMinutes(7));
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        commits.Add(Sha2, null, T0.AddMinutes(10), "src/b.ts");
        git.Files[(Sha1, File)] = Ok("x();\nk();\n");
        git.Files[(Sha2, "src/b.ts")] = Ok("y();\nk();\n");

        await Detector().DetectAsync(Token);

        Assert.Equal([T0.AddMinutes(10)], aiEdits.WrittenAskedBefore);
        Assert.Equal(2, filter.Seen.Count);
        Assert.Empty(filter.Seen[0].OtherAiWrittenTexts);
        Assert.Equal(["a();\nk();\n", "late();"], filter.Seen[1].OtherAiWrittenTexts);
    }

    // DECISIONS P2-29 (g): a region past a size limit gives no correction, and its edits are still matched.
    [Fact]
    public async Task ARegionOverTheLineLimit_GivesNoCorrection_ButItsEditsAreMatched()
    {
        var lines = Enumerable.Range(0, SilentGitCorrectionDetector.MaxRegionLines + 1).Select(i => $"v{i}();").ToArray();
        var write = aiEdits.Add(1, S1, 10, 0, File, null, string.Join('\n', lines) + "\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        lines[5] = "human();";
        git.Files[(Sha1, File)] = Ok(string.Join('\n', lines) + "\n");

        Assert.Equal(0, (await Detector().DetectAsync(Token)).Value);

        Assert.Empty(filter.Seen);
        Assert.Equal([(Sha1, Now, (IReadOnlyList<long>)[write.AiEdit.Id])], commits.Scanned, ScanComparer.Instance);
    }

    [Fact]
    public async Task ARegionWithTooManyEqualLinePairs_GivesNoCorrection_ButItsEditsAreMatched()
    {
        var braces = string.Concat(Enumerable.Repeat("}\n", 3500));
        var write = aiEdits.Add(1, S1, 10, 0, File, null, braces + "a();\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        git.Files[(Sha1, File)] = Ok(braces + "human();\n");

        Assert.Equal(0, (await Detector().DetectAsync(Token)).Value);

        Assert.Empty(filter.Seen);
        Assert.Equal([(Sha1, Now, (IReadOnlyList<long>)[write.AiEdit.Id])], commits.Scanned, ScanComparer.Instance);
    }

    [Fact]
    public async Task ARegionWhoseDiffIsOverTheEditDistanceLimit_GivesNoCorrection_ButItsEditsAreMatched()
    {
        var lines = Enumerable.Range(0, 3000).Select(i => $"v{i}();").ToArray();
        var write = aiEdits.Add(1, S1, 10, 0, File, null, string.Join('\n', lines) + "\n", T0);
        commits.Add(Sha1, null, T0.AddMinutes(5), File);
        var committed = lines.Select((line, i) => i % 2 == 0 ? line : $"human{i}();");
        git.Files[(Sha1, File)] = Ok(string.Join('\n', committed) + "\n");

        Assert.Equal(0, (await Detector().DetectAsync(Token)).Value);

        Assert.Empty(filter.Seen);
        Assert.Equal([(Sha1, Now, (IReadOnlyList<long>)[write.AiEdit.Id])], commits.Scanned, ScanComparer.Instance);
    }

    private static Result<string> Ok(string text) => Result<string>.Success(text);

    private static Redactor Redactor() => Tenet.Core.Redaction.Redactor.Create([]).Value;

    private SilentGitCorrectionDetector Detector() => new(
        commits, aiEdits, corrections, git, Redactor(), filter, new FixedClock(Now), NullLogger<SilentGitCorrectionDetector>.Instance);

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class RecordingFilter : INoiseFilter
    {
        public Func<CandidateHunk, bool> Drop { get; set; } = _ => false;

        public List<CandidateHunk> Seen { get; } = [];

        public bool Drops(CandidateHunk hunk)
        {
            Seen.Add(hunk);
            return Drop(hunk);
        }
    }

    private sealed class FakeCommits : ICommitScanStore
    {
        private readonly List<Commit> unscanned = [];

        public HashSet<string> ScannedPatches { get; } = [];

        public List<(string Sha, DateTimeOffset At, IReadOnlyList<long> Matched)> Scanned { get; } = [];

        public void Add(string sha, string? patchId, DateTimeOffset at, params string[] files) =>
            unscanned.Add(new Commit(sha, patchId, at, "dev", "msg", files));

        public Task<Result<IReadOnlyList<Commit>>> ListUnscannedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<Commit>>.Success([.. unscanned]));

        public Task<Result<bool>> IsPatchScannedAsync(string patchId, string exceptSha, CancellationToken cancellationToken) =>
            Task.FromResult(Result<bool>.Success(ScannedPatches.Contains(patchId)));

        public Task<Result<bool>> MarkScannedAsync(
            string sha, DateTimeOffset scannedAt, IReadOnlyList<long> matchedAiEditIds, CancellationToken cancellationToken)
        {
            Scanned.Add((sha, scannedAt, [.. matchedAiEditIds]));
            return Task.FromResult(Result<bool>.Success(true));
        }
    }

    private sealed class FakeAiEdits : IAiEditMatchStore
    {
        private readonly List<UnmatchedAiEdit> edits = [];

        public List<(string File, DateTimeOffset Before)> UnmatchedAsked { get; } = [];

        public List<DateTimeOffset> WrittenAskedBefore { get; } = [];

        public UnmatchedAiEdit Add(
            long id, string session, long lineOffset, int seq, string file, string? replaced, string written, DateTimeOffset at,
            string model = "m", bool replaceAll = false)
        {
            var edit = new UnmatchedAiEdit(
                new AiEdit(id, session, lineOffset, seq, model, file, null, written, at, AiEditSource.Live), replaced, replaceAll);
            edits.Add(edit);
            return edit;
        }

        public Task<Result<IReadOnlyList<UnmatchedAiEdit>>> ListUnmatchedAsync(
            string file, DateTimeOffset before, CancellationToken cancellationToken)
        {
            UnmatchedAsked.Add((file, before));
            return Task.FromResult(Result<IReadOnlyList<UnmatchedAiEdit>>.Success(
                [.. edits.Where(e => e.AiEdit.File == file && e.AiEdit.Timestamp < before)
                    .OrderBy(e => e.AiEdit.SessionId, StringComparer.Ordinal).ThenBy(e => e.AiEdit.LineOffset).ThenBy(e => e.AiEdit.Seq)]));
        }

        public Task<Result<IReadOnlyList<AiWrittenText>>> ListWrittenBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken)
        {
            WrittenAskedBefore.Add(before);
            return Task.FromResult(Result<IReadOnlyList<AiWrittenText>>.Success(
                [.. edits.Where(e => e.AiEdit.Timestamp < before).OrderBy(e => e.AiEdit.Id)
                    .Select(e => new AiWrittenText(e.AiEdit.Id, e.AiEdit.Timestamp, e.AiEdit.AfterText))]));
        }
    }

    private sealed class FakeCorrections : ICorrectionStore
    {
        public Result<bool> Answer { get; set; } = Result<bool>.Success(true);

        public List<NewCorrection> Added { get; } = [];

        public Task<Result<bool>> AddAsync(NewCorrection correction, CancellationToken cancellationToken)
        {
            if (Answer.IsSuccess)
            {
                Added.Add(correction);
            }

            return Task.FromResult(Answer);
        }

        public Task<Result<Correction?>> GetAsync(EvidenceRef evidence, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector only adds corrections.");

        public Task<Result<IReadOnlyList<Correction>>> ListUnclusteredAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector only adds corrections.");

        public Task<Result<IReadOnlyList<Correction>>> ListByClusterAsync(long clusterId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector only adds corrections.");
    }

    private sealed class FakeGit : IGitClient
    {
        public Dictionary<(string Sha, string Path), Result<string>> Files { get; } = [];

        public List<(string Sha, string Path, int Max)> Shown { get; } = [];

        public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken)
        {
            Shown.Add((revision, path, maxOutputBytes));
            return Task.FromResult(Files.TryGetValue((revision, path), out var text)
                ? text
                : Result<string>.Failure(new Error(ErrorCode.GitFailed, "no such file")));
        }

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector reads stored commits.");

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector reads stored commits.");

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector diffs in memory.");

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector diffs in memory.");

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector does not look for hooks.");

        public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector does not ask for git's version.");

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The detector reads stored commits.");

        public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used here.");
    }

    private sealed class ScanComparer : IEqualityComparer<(string Sha, DateTimeOffset At, IReadOnlyList<long> Matched)>
    {
        public static readonly ScanComparer Instance = new();

        public bool Equals((string Sha, DateTimeOffset At, IReadOnlyList<long> Matched) x, (string Sha, DateTimeOffset At, IReadOnlyList<long> Matched) y) =>
            x.Sha == y.Sha && x.At == y.At && x.Matched.SequenceEqual(y.Matched);

        public int GetHashCode((string Sha, DateTimeOffset At, IReadOnlyList<long> Matched) obj) => obj.Sha.GetHashCode(StringComparison.Ordinal);
    }
}

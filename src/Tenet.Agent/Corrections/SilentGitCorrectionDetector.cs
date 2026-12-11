using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Corrections;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Corrections;

/// <summary>
/// Silent corrections (SPEC.md §7.2, FR-4): for each commit not yet processed, compares the AI's final text of each
/// region it edited before the commit with the committed text of that region, runs the noise filters on each differing
/// hunk and stores what remains. Every AI edit it compared is matched to the commit, and the commit is marked processed,
/// in one transaction at the end (DECISIONS P2-29).
/// </summary>
public sealed partial class SilentGitCorrectionDetector : ICorrectionDetector
{
    /// <summary>The most of a committed file's text that is read (SPEC.md §7.2, §7.13; DECISIONS P2-6).</summary>
    internal const int MaxCommittedFileBytes = 4 * 1024 * 1024;

    /// <summary>The longest region compared (DECISIONS P2-29 (g)).</summary>
    internal const int MaxRegionLines = 10_000;

    /// <summary>The most equal (region line, committed line) pairs a region search visits (DECISIONS P2-29 (g)).</summary>
    internal const long MaxEqualLinePairs = 10_000_000;

    /// <summary>The most lines a region's diff removes and adds together (DECISIONS P2-29 (g)).</summary>
    internal const int MaxEditDistance = 2_000;

    private readonly ICommitScanStore commits;
    private readonly IAiEditMatchStore aiEdits;
    private readonly ICorrectionStore corrections;
    private readonly IGitClient git;
    private readonly IRedactor redactor;
    private readonly INoiseFilter noiseFilter;
    private readonly IClock clock;
    private readonly ILogger<SilentGitCorrectionDetector> logger;
    private readonly FinalAiTextBuilder regions = new();

    /// <summary>Creates the detector; <paramref name="noiseFilter"/> is the whole noise filter chain.</summary>
    public SilentGitCorrectionDetector(
        ICommitScanStore commits,
        IAiEditMatchStore aiEdits,
        ICorrectionStore corrections,
        IGitClient git,
        IRedactor redactor,
        INoiseFilter noiseFilter,
        IClock clock,
        ILogger<SilentGitCorrectionDetector> logger)
    {
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(aiEdits);
        ArgumentNullException.ThrowIfNull(corrections);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(noiseFilter);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        this.commits = commits;
        this.aiEdits = aiEdits;
        this.corrections = corrections;
        this.git = git;
        this.redactor = redactor;
        this.noiseFilter = noiseFilter;
        this.clock = clock;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<int>> DetectAsync(CancellationToken cancellationToken)
    {
        var pending = await commits.ListUnscannedAsync(cancellationToken).ConfigureAwait(false);
        if (!pending.IsSuccess)
        {
            return Result<int>.Failure(pending.Error);
        }

        var written = new WrittenTexts(aiEdits, pending.Value);
        var found = 0;
        foreach (var commit in pending.Value)
        {
            var scanned = await ScanAsync(commit, written, cancellationToken).ConfigureAwait(false);
            if (!scanned.IsSuccess)
            {
                return scanned;
            }

            found += scanned.Value;
        }

        return Result<int>.Success(found);
    }

    // One commit: nothing is marked until every file is done, so a run that stops part-way retries the whole commit
    // later; corrections found again then are not stored twice.
    private async Task<Result<int>> ScanAsync(Commit commit, WrittenTexts written, CancellationToken cancellationToken)
    {
        var patchScanned = false;
        if (commit.PatchId is { } patchId)
        {
            var duplicate = await commits.IsPatchScannedAsync(patchId, commit.Sha, cancellationToken).ConfigureAwait(false);
            if (!duplicate.IsSuccess)
            {
                return Result<int>.Failure(duplicate.Error);
            }

            patchScanned = duplicate.Value;
        }

        var context = new CommitContext(commit, patchScanned, written);
        var matched = new List<long>();
        var found = 0;
        foreach (var file in commit.Files.Distinct(StringComparer.Ordinal))
        {
            var edits = await aiEdits.ListUnmatchedAsync(file, commit.Timestamp, cancellationToken).ConfigureAwait(false);
            if (!edits.IsSuccess)
            {
                return Result<int>.Failure(edits.Error);
            }

            if (edits.Value.Count == 0)
            {
                continue;
            }

            // Every edit compared is matched, whatever came of it: a file with no language, no committed text, or a region
            // that is gone or too large gives no correction now and none later (DECISIONS P2-29 (c), (e), (g)).
            matched.AddRange(edits.Value.Select(edit => edit.AiEdit.Id));
            var stored = await ScanFileAsync(context, file, edits.Value, cancellationToken).ConfigureAwait(false);
            if (!stored.IsSuccess)
            {
                return stored;
            }

            found += stored.Value;
        }

        var marked = await commits.MarkScannedAsync(commit.Sha, clock.UtcNow, matched, cancellationToken).ConfigureAwait(false);
        return marked.IsSuccess ? Result<int>.Success(found) : Result<int>.Failure(marked.Error);
    }

    private async Task<Result<int>> ScanFileAsync(
        CommitContext context, string file, IReadOnlyList<UnmatchedAiEdit> edits, CancellationToken cancellationToken)
    {
        // A file that could never become a rule gives no correction (DECISIONS P2-29 (a)).
        if (AstGrepLanguages.ForFile(file) is not { } language)
        {
            return Result<int>.Success(0);
        }

        var committed = await CommittedLinesAsync(context.Commit.Sha, file, cancellationToken).ConfigureAwait(false);
        if (!committed.IsSuccess || committed.Value is null)
        {
            return committed.IsSuccess ? Result<int>.Success(0) : Result<int>.Failure(committed.Error);
        }

        var written = await context.WrittenAsync(cancellationToken).ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return Result<int>.Failure(written.Error);
        }

        var found = 0;
        foreach (var session in edits.GroupBy(edit => edit.AiEdit.SessionId, StringComparer.Ordinal))
        {
            foreach (var region in regions.Build(session.Select(edit => new RegionEdit(edit.AiEdit, edit.ReplacedText, edit.ReplaceAll))))
            {
                var stored = await StoreRegionAsync(context, language, region, committed.Value, written.Value, cancellationToken)
                    .ConfigureAwait(false);
                if (!stored.IsSuccess)
                {
                    return stored;
                }

                found += stored.Value;
            }
        }

        return Result<int>.Success(found);
    }

    // The committed file's lines, redacted and LF-normalised like the AI's text; null when the file has none to compare
    // with: too large (DECISIONS P2-6) or not readable from the commit, for example deleted by it (P2-29 (e)). Any other
    // failure stops the run, so the commit is retried.
    private async Task<Result<string[]?>> CommittedLinesAsync(string sha, string file, CancellationToken cancellationToken)
    {
        var shown = await git.ShowFileAsync(sha, file, MaxCommittedFileBytes, cancellationToken).ConfigureAwait(false);
        if (shown.IsSuccess)
        {
            return Result<string[]?>.Success(Lines(LineEndings.ToLf(redactor.Redact(shown.Value).Value)));
        }

        if (shown.Error.Code == ErrorCode.ProcessOutputTooLarge)
        {
            CommittedFileTooLarge(logger, redactor.Redact(file).Value, sha);
            return Result<string[]?>.Success(null);
        }

        if (shown.Error.Code == ErrorCode.GitFailed)
        {
            CommittedFileUnreadable(logger, redactor.Redact(file).Value, sha);
            return Result<string[]?>.Success(null);
        }

        return Result<string[]?>.Failure(shown.Error);
    }

    private async Task<Result<int>> StoreRegionAsync(
        CommitContext context,
        string language,
        EditedRegion region,
        string[] committed,
        IReadOnlyList<AiWrittenText> written,
        CancellationToken cancellationToken)
    {
        var regionLines = Lines(region.FinalText);
        if (regionLines.Length > MaxRegionLines)
        {
            return TooLarge(context, region);
        }

        if (RegionLocator.Find(regionLines, committed, MaxEqualLinePairs, out var tooLarge) is not { } span)
        {
            return tooLarge ? TooLarge(context, region) : Result<int>.Success(0);
        }

        var segment = new ArraySegment<string>(committed, span.First, span.Count);
        if (MyersLineDiff.Hunks(regionLines, segment, MaxEditDistance) is not { } hunks)
        {
            return TooLarge(context, region);
        }

        var chain = region.Chain.Select(edit => edit.Id).ToHashSet();
        string[] others = [.. written.Where(text => !chain.Contains(text.AiEditId)).Select(text => text.Text)];
        var found = 0;
        for (var index = 0; index < hunks.Count; index++)
        {
            var hunk = hunks[index];
            if (noiseFilter.Drops(new CandidateHunk(region.File, hunk.OldLines, hunk.NewLines, others, context.PatchScanned)))
            {
                continue;
            }

            var stored = await corrections.AddAsync(Correction(context.Commit, language, region, hunk, index), cancellationToken)
                .ConfigureAwait(false);
            if (!stored.IsSuccess)
            {
                return Result<int>.Failure(stored.Error);
            }

            found += stored.Value ? 1 : 0;
        }

        return Result<int>.Success(found);
    }

    // DECISIONS P2-29 (b): the model of the region's last edit; the commit's time. The region is placed by its first edit.
    private NewCorrection Correction(Commit commit, string language, EditedRegion region, LineHunk hunk, int index)
    {
        var first = region.Chain[0];
        return new NewCorrection(
            EvidenceRef.ForSilentGit(commit.Sha, first.SessionId, first.LineOffset, first.Seq, index),
            redactor.Redact(region.Chain[^1].Model),
            redactor.Redact(region.File),
            redactor.Redact(language),
            commit.Timestamp,
            redactor.Redact(string.Join('\n', hunk.OldLines)),
            redactor.Redact(string.Join('\n', hunk.NewLines)),
            null);
    }

    // DECISIONS P2-29 (g): a region past a size limit is a rewrite, not a correction to learn from.
    private Result<int> TooLarge(CommitContext context, EditedRegion region)
    {
        RegionTooLarge(logger, redactor.Redact(region.File).Value, context.Commit.Sha);
        return Result<int>.Success(0);
    }

    // An LF text's lines; a final line break ends the last line rather than starting an empty one.
    private static string[] Lines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var lines = text.Split('\n');
        return text.EndsWith('\n') ? lines[..^1] : lines;
    }

    [LoggerMessage(EventId = 40, Level = LogLevel.Information,
        Message = "Silent corrections skipped {File} in commit {Sha}: it is larger than 4 MiB.")]
    private static partial void CommittedFileTooLarge(ILogger logger, string file, string sha);

    [LoggerMessage(EventId = 41, Level = LogLevel.Information,
        Message = "Silent corrections found no {File} in commit {Sha} (deleted, or git could not read it); its regions are gone.")]
    private static partial void CommittedFileUnreadable(ILogger logger, string file, string sha);

    [LoggerMessage(EventId = 42, Level = LogLevel.Information,
        Message = "Silent corrections skipped a region of {File} in commit {Sha}: it is too large to compare.")]
    private static partial void RegionTooLarge(ILogger logger, string file, string sha);

    // The AI-written texts of one run: read once, up to the run's last commit, and only when a file needs them.
    private sealed class WrittenTexts(IAiEditMatchStore store, IReadOnlyList<Commit> commits)
    {
        private Result<IReadOnlyList<AiWrittenText>>? all;

        public async Task<Result<IReadOnlyList<AiWrittenText>>> AllAsync(CancellationToken cancellationToken) =>
            all is { IsSuccess: true } known
                ? known
                : all = await store.ListWrittenBeforeAsync(commits.Max(commit => commit.Timestamp), cancellationToken)
                    .ConfigureAwait(false);
    }

    // What every file of one commit shares: the commit, its duplicate-patch answer, and the AI-written texts made before
    // it, chosen once per commit from the run's texts.
    private sealed class CommitContext(Commit commit, bool patchScanned, WrittenTexts runTexts)
    {
        private IReadOnlyList<AiWrittenText>? written;

        public Commit Commit { get; } = commit;

        public bool PatchScanned { get; } = patchScanned;

        public async Task<Result<IReadOnlyList<AiWrittenText>>> WrittenAsync(CancellationToken cancellationToken)
        {
            if (written is not null)
            {
                return Result<IReadOnlyList<AiWrittenText>>.Success(written);
            }

            var all = await runTexts.AllAsync(cancellationToken).ConfigureAwait(false);
            if (!all.IsSuccess)
            {
                return all;
            }

            written = [.. all.Value.Where(text => text.Timestamp < Commit.Timestamp)];
            return Result<IReadOnlyList<AiWrittenText>>.Success(written);
        }
    }
}

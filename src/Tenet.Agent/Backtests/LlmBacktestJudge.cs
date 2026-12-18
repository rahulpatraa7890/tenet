using Tenet.Agent.Corrections;
using Tenet.Agent.Llm;
using Tenet.Core.Backtests;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// Labels the first <see cref="MaxLabelled"/> current hits of a backtest with call C5 (SPEC.md §7.6, §9; DECISIONS P3-6
/// (h), (o)). Each request holds the rule summary and the hit's line ±5 lines from the working tree, redacted, in data
/// sections (R-SEC-1, R-SEC-8), cut to 4,000 characters so a file of very long lines is never sent whole. A file that
/// cannot be read leaves its hit unlabelled; a used-up budget stops labelling; an output invalid three times leaves the
/// hit unlabelled; a timeout or failed request is the failure. Labels never change the counts.
/// </summary>
public sealed class LlmBacktestJudge : IBacktestJudge
{
    /// <summary>How many current hits are labelled, in the evidence's order (file, then line).</summary>
    public const int MaxLabelled = 5;

    // The hit's line and this many lines before and after it (SPEC.md §9, C5).
    private const int ContextLines = 5;

    // The judge reads at most what ast-grep may check as a snippet (SPEC.md §7.13).
    private const int MaxFileBytes = 1024 * 1024;

    private readonly LlmCallRunner runner;
    private readonly IGuardedFiles files;
    private readonly string repoRoot;
    private readonly IRedactor redactor;

    /// <summary>A judge over the working tree of <paramref name="repoRoot"/>, read through <paramref name="files"/>.</summary>
    public LlmBacktestJudge(LlmCallRunner runner, IGuardedFiles files, string repoRoot, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(redactor);
        this.runner = runner;
        this.files = files;
        this.repoRoot = repoRoot;
        this.redactor = redactor;
    }

    /// <inheritdoc />
    public async Task<Result<BacktestEvidence>> LabelAsync(BacktestEvidence evidence, string summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(summary);
        var hits = evidence.CurrentHits.ToArray();
        var summarySection = new PromptSection("summary", redactor.Redact(summary));
        for (var i = 0; i < Math.Min(MaxLabelled, hits.Length); i++)
        {
            if (Snippet(hits[i]) is not { } snippet)
            {
                continue;
            }

            // Redacted before the cut, so a secret across the cut is replaced whole (R-SEC-1); the cut text is wrapped again.
            var cut = SnippetCut.Cut(redactor.Redact(snippet).Value, (2 * ContextLines) + 1);
            var input = new LlmInput([summarySection], [new PromptSection("snippet", redactor.Redact(cut))]);
            var judged = await runner.RunAsync(C5Call.Call, input, cancellationToken).ConfigureAwait(false);
            if (judged.IsSuccess)
            {
                hits[i] = hits[i] with { Label = new HitLabel(judged.Value.LikelyReal, C5Call.Reason(judged.Value)) };
            }
            else if (judged.Error.Code == ErrorCode.LlmBudgetUsedUp)
            {
                // R-LLM-6: a clean stop; the rest stay unlabelled.
                break;
            }
            else if (judged.Error.Code != ErrorCode.LlmRefused)
            {
                return Result<BacktestEvidence>.Failure(judged.Error);
            }
        }

        return Result<BacktestEvidence>.Success(evidence with { CurrentHits = hits });
    }

    // The hit's line with up to five lines before and after it; null when the file cannot be read.
    private string? Snippet(CurrentHit hit)
    {
        // The hit's file is repo-relative; IGuardedFiles takes the full path under the repository root.
        var text = files.ReadText(repoRoot, Path.Combine(repoRoot, hit.File), MaxFileBytes);
        if (!text.IsSuccess || text.Value is null)
        {
            return null;
        }

        var lines = LineEndings.ToLf(text.Value).Split('\n');
        var first = Math.Max(hit.Line - ContextLines, 1);
        var last = Math.Min(hit.Line + ContextLines, lines.Length);
        return first > last ? null : string.Join('\n', lines[(first - 1)..last]);
    }
}

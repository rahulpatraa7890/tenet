using Microsoft.Extensions.Logging;
using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Corrections;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Corrections;

/// <summary>
/// Chat corrections (SPEC.md §7.3, FR-5): for each user message not yet judged, the C1 pre-filter (§9.1 item 1) drops
/// what cannot be a correction; the rest is shown to the small model with the most recent AI edit before it (call C1).
/// A "yes" is stored with <c>source = chat</c>. Every message is marked judged once it is decided, so it is never sent
/// again (DECISIONS P2-30).
/// </summary>
public sealed partial class ChatCorrectionDetector : ICorrectionDetector
{
    private readonly IChatScanStore messages;
    private readonly ICorrectionStore corrections;
    private readonly LlmCallRunner runner;
    private readonly IRedactor redactor;
    private readonly IClock clock;
    private readonly int maxCorrectionLines;
    private readonly ILogger<ChatCorrectionDetector> logger;

    /// <summary>
    /// Creates the detector; <paramref name="maxCorrectionLines"/> is the repo config's
    /// <c>learning.max_correction_lines</c>, the most lines of the AI edit sent to C1.
    /// </summary>
    public ChatCorrectionDetector(
        IChatScanStore messages,
        ICorrectionStore corrections,
        LlmCallRunner runner,
        IRedactor redactor,
        IClock clock,
        int maxCorrectionLines,
        ILogger<ChatCorrectionDetector> logger)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(corrections);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCorrectionLines);
        ArgumentNullException.ThrowIfNull(logger);
        this.messages = messages;
        this.corrections = corrections;
        this.runner = runner;
        this.redactor = redactor;
        this.clock = clock;
        this.maxCorrectionLines = maxCorrectionLines;
        this.logger = logger;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Fails with LlmBudgetUsedUp when the call budget is used up (a clean stop, R-LLM-6), or with Timeout,
    /// LlmRequestFailed or DatabaseBusy; corrections stored before the failure are kept and the message being judged
    /// stays unjudged (DECISIONS P2-30 (f)).
    /// </remarks>
    public async Task<Result<int>> DetectAsync(CancellationToken cancellationToken)
    {
        var sessions = await messages.ListSessionsWithUnjudgedAsync(cancellationToken).ConfigureAwait(false);
        if (!sessions.IsSuccess)
        {
            return Result<int>.Failure(sessions.Error);
        }

        var found = 0;
        foreach (var session in sessions.Value)
        {
            var judged = await JudgeSessionAsync(session, cancellationToken).ConfigureAwait(false);
            if (!judged.IsSuccess)
            {
                return judged;
            }

            found += judged.Value;
        }

        return Result<int>.Success(found);
    }

    private async Task<Result<int>> JudgeSessionAsync(string session, CancellationToken cancellationToken)
    {
        var unjudged = await messages.ListUnjudgedAsync(session, cancellationToken).ConfigureAwait(false);
        if (!unjudged.IsSuccess)
        {
            return Result<int>.Failure(unjudged.Error);
        }

        var edits = await messages.ListAiEditsAsync(session, cancellationToken).ConfigureAwait(false);
        if (!edits.IsSuccess)
        {
            return Result<int>.Failure(edits.Error);
        }

        var found = 0;
        foreach (var message in unjudged.Value)
        {
            var judged = await JudgeAsync(message, edits.Value, cancellationToken).ConfigureAwait(false);
            if (!judged.IsSuccess)
            {
                return Result<int>.Failure(judged.Error);
            }

            found += judged.Value ? 1 : 0;
        }

        return Result<int>.Success(found);
    }

    // True when a correction was newly stored. The message is marked judged only after it is decided.
    private async Task<Result<bool>> JudgeAsync(
        ChatUserMessage message, IReadOnlyList<SessionAiEdit> edits, CancellationToken cancellationToken)
    {
        var stored = false;
        var corrected = MostRecentEditBefore(message, edits);
        if (corrected is not null
            && AstGrepLanguages.ForFile(corrected.AiEdit.File) is { } language
            && !C1PreFilter.Drops(message.Text))
        {
            var answer = await runner.RunAsync(C1Call.Call, Input(message, corrected), cancellationToken).ConfigureAwait(false);
            if (!answer.IsSuccess && answer.Error.Code != ErrorCode.LlmRefused)
            {
                return Result<bool>.Failure(answer.Error);
            }

            if (!answer.IsSuccess)
            {
                // R-LLM-2: recorded as a failure (in llm_usage); the message is skipped and never sent again.
                MessageRefused(logger, message.SessionId, message.LineOffset, message.Seq);
            }
            else if (C1Call.IsYes(answer.Value))
            {
                var added = await corrections.AddAsync(
                    Correction(message, corrected, language, edits, answer.Value.RuleStatement!), cancellationToken).ConfigureAwait(false);
                if (!added.IsSuccess)
                {
                    return added;
                }

                stored = added.Value;
            }
        }

        // Storing and marking are two short transactions (R-PERF-5). If the mark fails after the store, the next run asks
        // again; the result cache answers without a request, and (source, evidence_ref) keeps the correction to one row.
        var marked = await messages.MarkJudgedAsync(message.EventId, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        return marked.IsSuccess ? Result<bool>.Success(stored) : Result<bool>.Failure(marked.Error);
    }

    // SPEC.md §7.3: the most recent AI edit of the same session before the message, in transcript order; null when
    // none comes before it (the pre-filter's first rule).
    private static SessionAiEdit? MostRecentEditBefore(ChatUserMessage message, IReadOnlyList<SessionAiEdit> edits) =>
        edits.LastOrDefault(edit => IsBefore(edit.AiEdit, message));

    private static bool IsBefore(AiEdit edit, ChatUserMessage message) =>
        edit.LineOffset < message.LineOffset || (edit.LineOffset == message.LineOffset && edit.Seq < message.Seq);

    // SPEC.md §9 C1 row: the message, and the edit's written text cut to its first learning.max_correction_lines lines
    // and 4,000 characters (DECISIONS P2-14, P2-30 (b)). Stored text is redacted again before it is sent (R-SEC-1), and
    // before the cut, so a secret across the cut is replaced whole; the cut text is wrapped again.
    private LlmInput Input(ChatUserMessage message, SessionAiEdit corrected) => new(
        [],
        [
            new PromptSection("user_message", redactor.Redact(message.Text)),
            new PromptSection(
                "ai_edit",
                redactor.Redact(SnippetCut.Cut(redactor.Redact(corrected.AiEdit.AfterText).Value, maxCorrectionLines))),
        ]);

    // DECISIONS P2-30 (b), (c), (d): before is the corrected edit's whole written text; after is the region after the
    // first later edit to it; model and file are the corrected edit's, ts the message's.
    private NewCorrection Correction(
        ChatUserMessage message, SessionAiEdit corrected, string language, IReadOnlyList<SessionAiEdit> edits, string ruleStatement)
    {
        var before = LineEndings.ToLf(corrected.AiEdit.AfterText);
        var after = ChatCorrectionAfter.Find(
            corrected.AiEdit.File, before, edits.Where(edit => !IsBefore(edit.AiEdit, message)));
        return new NewCorrection(
            EvidenceRef.ForChat(message.SessionId, message.LineOffset, message.Seq),
            redactor.Redact(corrected.AiEdit.Model),
            redactor.Redact(corrected.AiEdit.File),
            redactor.Redact(language),
            message.Timestamp,
            redactor.Redact(before),
            after is null ? null : redactor.Redact(after),
            redactor.Redact(ruleStatement.Trim()));
    }

    [LoggerMessage(EventId = 60, Level = LogLevel.Warning,
        Message = "Chat corrections skipped the user message at {SessionId}:{LineOffset}:{Seq}: the model's output failed validation three times.")]
    private static partial void MessageRefused(ILogger logger, string sessionId, long lineOffset, int seq);
}

using Microsoft.Extensions.Logging;
using Tenet.Checks.Targets;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Text;

namespace Tenet.Hooks.Checks;

/// <summary>
/// <c>tenet hook git pre-commit</c> (SPEC.md §3.1, §4.2, §4.3, §7.8, §7.12, §7.16; FR-10, FR-11, FR-17, FR-21): the staged
/// selection of <c>tenet check --staged</c> (the staged lines; a file with unstaged changes too is checked from the index,
/// which is what the commit holds; DECISIONS T4.6-b, W4-d T4.5 (8)), narrowed to the files some rule matches before any is
/// read (review F2), recorded with the source <c>pre-commit</c>. The message is for the developer, or for the model when an
/// agent runs the commit (Claude Code sets <c>CLAUDECODE=1</c> in its Bash tool; DECISIONS W4-f T4.6-1). Notices and rule
/// files that do not load are printed for the developer (T4.6-4). <c>TENET_BYPASS</c> with a reason marks the block
/// violations <c>bypassed</c> and lets the commit go on (DECISIONS W4-d T4.6 (2), (3)), except when an agent runs the commit
/// (T4.6-Q1); then the notes are logged, not printed (T4.6-e). Rule health runs last, for the rules the run touched, but not
/// when the commit is blocked (owner decision 2026-12-18, DECISIONS T4.6-i), and a demotion is announced as a note
/// (T4.10-5). No LLM is involved (R-ARCH-5).
/// </summary>
public sealed partial class PreCommitCheck
{
    /// <summary>The variable that lets a commit with block violations go on (SPEC.md §7.16).</summary>
    public const string BypassVariable = "TENET_BYPASS";

    /// <summary>The variable Claude Code sets to <c>1</c> in its Bash tool's environment (confirmed live, T4.6).</summary>
    public const string AgentVariable = "CLAUDECODE";

    // The longest bypass reason kept, as for a suppression reason (DECISIONS W4-d T4.6 (3), W4-c).
    private const int MaxReasonLength = 500;

    private readonly string repoRoot;
    private readonly IRuleFileStore rules;
    private readonly Func<Func<string, bool>, CancellationToken, Task<Result<CheckTargets>>> stagedTargets;
    private readonly ICheckRunner runner;
    private readonly IViolationStore violations;
    private readonly IFailureMessageRenderer renderer;
    private readonly IRedactor redactor;
    private readonly IEnvironmentVariables environment;
    private readonly RuleHealthStep health;
    private readonly ILogger logger;

    /// <summary>
    /// Creates the pre-commit check of the repository at <paramref name="repoRoot"/>. <paramref name="stagedTargets"/> gives
    /// the staged selection (<c>tenet check --staged</c>, with <c>checks.changed_lines_only</c> applied) narrowed to the files
    /// its filter accepts, which it applies before reading any staged content; <paramref name="runner"/>
    /// attributes each violation to the recorded AI edit's model (SPEC.md §7.9).
    /// </summary>
    public PreCommitCheck(
        string repoRoot,
        IRuleFileStore rules,
        Func<Func<string, bool>, CancellationToken, Task<Result<CheckTargets>>> stagedTargets,
        ICheckRunner runner,
        IViolationStore violations,
        IFailureMessageRenderer renderer,
        IRedactor redactor,
        IEnvironmentVariables environment,
        RuleHealthStep health,
        ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(stagedTargets);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(violations);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(logger);
        this.repoRoot = repoRoot;
        this.rules = rules;
        this.stagedTargets = stagedTargets;
        this.runner = runner;
        this.violations = violations;
        this.renderer = renderer;
        this.redactor = redactor;
        this.environment = environment;
        this.health = health;
        this.logger = logger;
    }

    /// <summary>The <see cref="HookWork"/> of pre-commit.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var loaded = await rules.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<HookResponse>.Failure(loaded.Error);
        }

        var notes = new List<string>();
        notes.AddRange(loaded.Value.Failures.Select(failure => failure.Error.Message));
        var active = loaded.Value.Rules.Where(rule => rule.Mode != RuleMode.Off).ToList();
        if (active.Count == 0)
        {
            return Respond(HookResponse.Nothing, notes);
        }

        // Only the staged files some rule matches are selected, before any staged content is read (review F2); a deleted
        // file is not selected (SPEC.md §7.8 step 3).
        var matchers = active.Select(rule => RuleFileMatcher.For(rule.Check)).ToList();
        var selected = await stagedTargets(file => matchers.Any(matcher => matcher.Matches(file)), cancellationToken).ConfigureAwait(false);
        if (!selected.IsSuccess)
        {
            return Result<HookResponse>.Failure(selected.Error);
        }

        var targets = selected.Value;
        notes.AddRange(targets.Notices.Select(notice => notice.Message));
        var files = targets.Files;
        if (files.Count == 0)
        {
            return Respond(HookResponse.Nothing, notes);
        }

        var run = await runner.RunAsync(
            new CheckRunRequest(
                repoRoot, active, files, targets.ChangedLines, ViolationSource.PreCommit, null, null, null, FindUnusedSuppressions: false)
            {
                StagedFiles = targets.StagedFiles,
            },
            cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<HookResponse>.Failure(run.Error);
        }

        notes.AddRange(run.Value.Notices.Select(notice => notice.Line > 0 ? $"{notice.File}:{notice.Line}: {notice.Message}" : notice.Message));
        var response = await RespondToViolationsAsync(run.Value.Reported, notes, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccess)
        {
            return Result<HookResponse>.Failure(response.Error);
        }

        // Rule health last, after a bypass is recorded (a bypass counts as a false alarm; SPEC.md §7.12, §7.16), and not at
        // all when the commit is blocked: the database does not observe cancellation, and an overrun would lose the block
        // (owner decision 2026-12-18, DECISIONS T4.6-i).
        var demotions = await health.RunAsync(
            request,
            TouchedRules.FileModesOf(active, run.Value.CheckedRuleIds),
            blocking: response.Value.HasBlockModeViolation,
            cancellationToken).ConfigureAwait(false);
        notes.AddRange(demotions.Select(demotion => demotion.Message));
        return Respond(response.Value, notes);
    }

    // The message of the reported violations; a commit with block violations stops unless TENET_BYPASS with a reason lets it go
    // on, which marks them bypassed.
    private async Task<Result<HookResponse>> RespondToViolationsAsync(
        IReadOnlyList<ReportedViolation> reported, List<string> notes, CancellationToken cancellationToken)
    {
        if (reported.Count == 0)
        {
            return Result<HookResponse>.Success(HookResponse.Nothing);
        }

        var audience = AgentRunsTheCommit ? FailureAudience.Model : FailureAudience.Developer;
        var message = renderer.Render([.. reported.Select(violation => violation.Item)], audience);
        var blocking = reported.Where(violation => violation.Mode == RuleMode.Block).Select(violation => violation.Item.ViolationId).ToList();
        if (blocking.Count == 0)
        {
            return Result<HookResponse>.Success(HookResponse.Violations(message, hasBlockModeViolation: false));
        }

        if (BypassReason(notes) is not { } reason)
        {
            return Result<HookResponse>.Success(HookResponse.Violations(message, hasBlockModeViolation: true));
        }

        var bypassed = await violations.TransitionAsync(blocking, ViolationStatus.Bypassed, reason, cancellationToken).ConfigureAwait(false);
        if (!bypassed.IsSuccess)
        {
            return Result<HookResponse>.Failure(bypassed.Error);
        }

        Bypassed(logger, blocking.Count);
        notes.Add(FormattableString.Invariant($"commit allowed: {BypassVariable} ({blocking.Count} violation(s) recorded as bypassed)"));
        return Result<HookResponse>.Success(HookResponse.Violations(message, hasBlockModeViolation: false));
    }

    // The redacted reason of TENET_BYPASS, cut to 500 UTF-16 code units without splitting a surrogate pair; null when it is
    // unset, or blank (then a note says it is not honoured). The reason is never logged.
    private Redacted<string>? BypassReason(List<string> notes)
    {
        var value = environment.Get(BypassVariable);
        if (value is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            notes.Add($"{BypassVariable} needs a reason; not honoured");
            return null;
        }

        // DECISIONS T4.6-Q1: an agent that runs the commit cannot bypass; the pre-tool-use guard's match can be avoided.
        if (AgentRunsTheCommit)
        {
            notes.Add($"{BypassVariable} is not honoured when an AI agent runs the commit");
            return null;
        }

        var reason = redactor.Redact(value.Trim());
        if (reason.Value.Length <= MaxReasonLength)
        {
            return reason;
        }

        var length = char.IsHighSurrogate(reason.Value[MaxReasonLength - 1]) ? MaxReasonLength - 1 : MaxReasonLength;
        return redactor.Redact(reason.Value[..length]);
    }

    // Claude Code sets CLAUDECODE=1 in its Bash tool's environment (DECISIONS W4-f T4.6-1, confirmed live in T4.6).
    private bool AgentRunsTheCommit => environment.Get(AgentVariable) == "1";

    // Each note on its own line, escaped for the terminal (R-SEC-9), after the message. When an agent runs the commit the
    // notes are logged instead, so it sees only the message (DECISIONS T4.6-e).
    private Result<HookResponse> Respond(HookResponse response, List<string> notes)
    {
        if (AgentRunsTheCommit)
        {
            foreach (var note in notes)
            {
                NoteLogged(logger, note);
            }

            return Result<HookResponse>.Success(response);
        }

        return Result<HookResponse>.Success(
            response.WithDeveloperNotes(string.Concat(notes.Select(note => $"tenet: {TerminalText.Escape(note.ReplaceLineEndings(" "))}\n"))));
    }

    [LoggerMessage(EventId = 150, Level = LogLevel.Warning, Message = "pre-commit (run by an AI agent): {Note}")]
    private static partial void NoteLogged(ILogger logger, string note);

    [LoggerMessage(EventId = 148, Level = LogLevel.Warning, Message = "pre-commit: TENET_BYPASS recorded {Count} block violation(s) as bypassed")]
    private static partial void Bypassed(ILogger logger, int count);
}

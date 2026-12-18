using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Hooks.Checks;

/// <summary>
/// The check of an AI tool's post-tool-use hook (SPEC.md §3.1, §4.2, §4.3, §7.8; FR-10, FR-11): the edited file only, the
/// lines the edit wrote only (unless <c>checks.changed_lines_only</c> is off), with the session's stored model (SPEC.md
/// §3.3, §7.9; DECISIONS W4-f T4.6-2). Warn and block violations come back as the model-facing message. Hit-filter notices
/// and rule files that do not load are logged, never sent to the model (DECISIONS W4-f T4.6-4). A file outside the root, a
/// link, a missing file or one no rule matches starts no check engine (DECISIONS W4-d T4.6 (6)); an edit whose lines the
/// payload did not give runs no check and fails open (W4-d T4.6 (1)). No LLM is involved (R-ARCH-5).
/// </summary>
public sealed partial class EditCheck
{
    private readonly string repoRoot;
    private readonly IRuleFileStore rules;
    private readonly ISessionStore sessions;
    private readonly IGuardedFiles files;
    private readonly Func<ChangedLines, ICheckRunner> runnerFor;
    private readonly IFailureMessageRenderer renderer;
    private readonly IRedactor redactor;
    private readonly bool changedLinesOnly;
    private readonly TouchedRules touched;
    private readonly ILogger logger;

    /// <summary>
    /// Creates the check of the repository at <paramref name="repoRoot"/>. <paramref name="runnerFor"/> gives the check
    /// runner for one edit: its hit filters must not honour a suppression on the edit's lines (DECISIONS W4-f T4.6-3).
    /// The rules a run checked are recorded in <paramref name="touched"/> for the rule-health step (SPEC.md §7.12).
    /// </summary>
    public EditCheck(
        string repoRoot,
        IRuleFileStore rules,
        ISessionStore sessions,
        IGuardedFiles files,
        Func<ChangedLines, ICheckRunner> runnerFor,
        IFailureMessageRenderer renderer,
        IRedactor redactor,
        bool changedLinesOnly,
        TouchedRules touched,
        ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(runnerFor);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(touched);
        ArgumentNullException.ThrowIfNull(logger);
        this.repoRoot = repoRoot;
        this.rules = rules;
        this.sessions = sessions;
        this.files = files;
        this.runnerFor = runnerFor;
        this.renderer = renderer;
        this.redactor = redactor;
        this.changedLinesOnly = changedLinesOnly;
        this.touched = touched;
        this.logger = logger;
    }

    /// <summary>The <see cref="HookWork"/> of the check: violations of the edit, or <see cref="HookResponse.Nothing"/>.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request is not AgentHookRequest { Edit: { } edit } agent)
        {
            return Nothing;
        }

        var loaded = await rules.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<HookResponse>.Failure(loaded.Error);
        }

        foreach (var failure in loaded.Value.Failures)
        {
            RuleFileNotLoaded(logger, failure.Error.Message);
        }

        var active = loaded.Value.Rules.Where(rule => rule.Mode != RuleMode.Off).ToList();
        if (active.Count == 0)
        {
            return Nothing;
        }

        if (edit.FilePath is not { } fullPath)
        {
            EditUnreadable(logger);
            return Result<HookResponse>.Failure(new Error(
                ErrorCode.HookPayloadInvalid, "the hook payload did not say which lines the edit wrote; nothing was checked."));
        }

        if (File(fullPath) is not { } file)
        {
            return Nothing;
        }

        var matching = active.Where(rule => RuleFileMatcher.For(rule.Check).Matches(file)).ToList();
        if (matching.Count == 0)
        {
            return Nothing;
        }

        var stored = await sessions.GetAsync(agent.SessionId, cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<HookResponse>.Failure(stored.Error);
        }

        var written = edit.ChangedLines is { } lines ? ChangedLines.OfEdit(file, lines) : ChangedLines.OfWholeFile(file);
        var run = await runnerFor(written).RunAsync(
            new CheckRunRequest(
                repoRoot,
                matching,
                [file],
                changedLinesOnly ? written : null,
                ViolationSource.Hook,
                agent.SessionId,
                agent.Tool,
                stored.Value?.Model,
                FindUnusedSuppressions: false),
            cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<HookResponse>.Failure(run.Error);
        }

        touched.Record(matching, run.Value.CheckedRuleIds);
        foreach (var notice in run.Value.Notices)
        {
            NoticeLogged(logger, notice.File, notice.Line, notice.Message);
        }

        var reported = run.Value.Reported;
        return reported.Count == 0
            ? Nothing
            : Result<HookResponse>.Success(HookResponse.Violations(
                renderer.Render([.. reported.Select(violation => violation.Item)], FailureAudience.Model),
                reported.Any(violation => violation.Mode == RuleMode.Block)));
    }

    private static Result<HookResponse> Nothing => Result<HookResponse>.Success(HookResponse.Nothing);

    // The repository-relative path of the edited file, or null when it is outside the root, a link, or missing.
    private string? File(string fullPath)
    {
        if (EditedFilePath.RelativeTo(repoRoot, fullPath) is not { } file)
        {
            FileNotChecked(logger, "it is outside the repository");
            return null;
        }

        // A link anywhere below the root, or a missing file, is never checked. A file over the read limit or not UTF-8 is
        // still checked: its hits get the hash of the empty string (SPEC.md §7.8 Details).
        var read = files.ReadText(repoRoot, fullPath, Tenet.Checks.HitFilters.SuppressionFilter.MaxFileBytes);
        if (!read.IsSuccess && read.Error.Code == ErrorCode.PathIsLink)
        {
            FileNotChecked(logger, "it or a folder above it is a link");
            return null;
        }

        if (read.IsSuccess && read.Value is null)
        {
            FileNotChecked(logger, "it does not exist");
            return null;
        }

        return file;
    }

    [LoggerMessage(EventId = 140, Level = LogLevel.Warning, Message = "check: a rule file did not load and was not checked: {Reason}")]
    private static partial void RuleFileNotLoaded(ILogger logger, string reason);

    [LoggerMessage(EventId = 141, Level = LogLevel.Warning,
        Message = "check: the hook payload did not say which lines the edit wrote; nothing was checked")]
    private static partial void EditUnreadable(ILogger logger);

    [LoggerMessage(EventId = 142, Level = LogLevel.Information, Message = "check: the edited file was not checked: {Reason}")]
    private static partial void FileNotChecked(ILogger logger, string reason);

    [LoggerMessage(EventId = 143, Level = LogLevel.Warning, Message = "check: {File}:{Line}: {Notice}")]
    private static partial void NoticeLogged(ILogger logger, string file, int line, string notice);
}

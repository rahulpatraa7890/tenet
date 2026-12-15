using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Checks.Runs;

/// <summary>
/// The check run of SPEC.md §7.8 (Pipeline, R-PAT-6): effective modes, one engine run, the hit filters, the recording of
/// violations, fixed detection and unused suppressions. It reports from the hits left after filtering, never from a stored
/// status (DECISIONS W4-f T4.3-3): a hit whose stored row is fixed, suppressed or bypassed moves that row back to open. No
/// LLM is involved (R-ARCH-2).
/// </summary>
public sealed class CheckRunner : ICheckRunner
{
    private readonly ICheckEngine engine;
    private readonly IHitFilter filters;
    private readonly IViolationStore violations;
    private readonly IRuleHealthStore health;
    private readonly IRedactor redactor;
    private readonly IClock clock;
    private readonly HitKeys keys;
    private readonly UnusedSuppressionFinder unusedSuppressions;
    private readonly IModelAttributor? attributor;

    /// <summary>
    /// Creates a runner that stores every violation with the request's model (an agent hook: the session's model, SPEC.md
    /// §7.9); <paramref name="filters"/> is the hit filter chain, changed lines first.
    /// </summary>
    public CheckRunner(
        ICheckEngine engine,
        IHitFilter filters,
        IViolationStore violations,
        IRuleHealthStore health,
        IGuardedFiles files,
        IRedactor redactor,
        IClock clock,
        ILogger logger)
        : this(engine, filters, violations, health, files, redactor, clock, logger, null)
    {
    }

    /// <summary>
    /// Creates a runner that stores each violation with the model <paramref name="attributor"/> gives for its hit (pre-commit
    /// and <c>tenet check</c>: the recorded AI edit's model; SPEC.md §7.9). An attributor failure is the run's failure; the
    /// caller's attributor decides whether a failure is possible (DECISIONS T5.1-b).
    /// </summary>
    public CheckRunner(
        ICheckEngine engine,
        IHitFilter filters,
        IViolationStore violations,
        IRuleHealthStore health,
        IGuardedFiles files,
        IRedactor redactor,
        IClock clock,
        ILogger logger,
        IModelAttributor? attributor)
    {
        this.attributor = attributor;
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(violations);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        this.engine = engine;
        this.filters = filters;
        this.violations = violations;
        this.health = health;
        this.redactor = redactor;
        this.clock = clock;
        keys = new HitKeys(files, redactor, logger);
        unusedSuppressions = new UnusedSuppressionFinder(files);
    }

    /// <inheritdoc/>
    public async Task<Result<CheckRunResult>> RunAsync(CheckRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ci = request.Source == ViolationSource.Ci;

        // Step 1: the rules that run, with their effective modes (CI uses the rule file's mode, §7.12 step 3).
        var modes = await EffectiveModesAsync(request.Rules, ci, cancellationToken).ConfigureAwait(false);
        if (!modes.IsSuccess)
        {
            return Result<CheckRunResult>.Failure(modes.Error);
        }

        var running = request.Rules
            .Where(rule => modes.Value[rule.Id] != RuleMode.Off)
            .Select(rule => (Rule: rule, Matcher: RuleFileMatcher.For(rule.Check)))
            .Select(entry => (entry.Rule, Files: request.Files.Where(entry.Matcher.Matches).ToHashSet(StringComparer.Ordinal)))
            .Where(entry => entry.Files.Count > 0)
            .ToList();
        var checkedFiles = request.Files.Where(file => running.Any(entry => entry.Files.Contains(file))).Distinct(StringComparer.Ordinal).ToList();

        // Step 2: one engine run, each rule with its check.fix, so hits carry their replacement (DECISIONS T4.3-6).
        IReadOnlyList<Hit> hits = [];
        if (running.Count > 0)
        {
            var run = await engine.RunAsync([.. running.Select(entry => entry.Rule.Check with { Fix = entry.Rule.Fix })], request.RepositoryRoot, checkedFiles, cancellationToken)
                .ConfigureAwait(false);
            if (!run.IsSuccess)
            {
                return Result<CheckRunResult>.Failure(run.Error);
            }

            hits = run.Value;
        }

        // Every hit must belong to a rule this run gave the engine; anything else means its output cannot be trusted.
        if (hits.Any(hit => !running.Exists(entry => entry.Rule.Id == hit.RuleId)))
        {
            return Result<CheckRunResult>.Failure(new Error(
                ErrorCode.CheckEngineFailed, "The check engine reported a rule it was not asked to run, so the result cannot be trusted."));
        }

        var keyed = keys.Key(request.RepositoryRoot, hits);

        // Local wrong and not_wanted marks hide a hit, except in CI (DECISIONS W4-d T4.3 (3)).
        var marked = ci ? Result<HashSet<(string, string, string)>>.Success([]) : await MarksAsync(keyed, cancellationToken).ConfigureAwait(false);
        if (!marked.IsSuccess)
        {
            return Result<CheckRunResult>.Failure(marked.Error);
        }

        var unmarked = keyed.Where(key => !marked.Value.Contains((key.Hit.RuleId, key.Hit.File, key.ContentHash))).ToList();
        // Step 3: the hit filters. Two equal hits (two matches on one line) keep their own keys: the filters keep the
        // hits' order, so each one takes the next key of its value.
        var filtered = filters.Filter([.. unmarked.Select(key => key.Hit)], new HitFilterContext(request.RepositoryRoot, request.ChangedLines));
        var keysOf = unmarked.GroupBy(key => key.Hit).ToDictionary(group => group.Key, group => new Queue<KeyedHit>(group));

        // Steps 4 and 6: record, once per key, and bring each stored row to what this run found. The kept hits come first,
        // so the stored row of kept hit i is row i.
        var asked = filtered.Kept.Select(hit => (Hit: hit, Reason: (Redacted<string>?)null))
            .Concat(filtered.Suppressed.Select(suppressed => (suppressed.Hit, Reason: (Redacted<string>?)suppressed.Reason)))
            .Select(entry => (Key: keysOf[entry.Hit].Dequeue(), entry.Reason))
            .ToList();
        var stored = await RecordAsync(request, asked, modes.Value, cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<CheckRunResult>.Failure(stored.Error);
        }

        // Step 7: fixed detection against every hit before the filters.
        var fixedDone = await MarkFixedAsync(request, running, checkedFiles, keyed, cancellationToken).ConfigureAwait(false);
        if (!fixedDone.IsSuccess)
        {
            return Result<CheckRunResult>.Failure(fixedDone.Error);
        }

        // Step 5: warn and block violations are reported, by file, line and rule id.
        var messages = running.ToDictionary(entry => entry.Rule.Id, entry => entry.Rule.Message, StringComparer.Ordinal);
        var reported = filtered.Kept
            .Select((hit, i) => (Hit: hit, Id: stored.Value[i].Id, Mode: modes.Value[hit.RuleId]))
            .Where(entry => entry.Mode is RuleMode.Warn or RuleMode.Block)
            .OrderBy(entry => entry.Hit.File, StringComparer.Ordinal)
            .ThenBy(entry => entry.Hit.Line)
            .ThenBy(entry => entry.Hit.RuleId, StringComparer.Ordinal)
            .Select(entry => new ReportedViolation(
                new FailureMessageItem(
                    entry.Id,
                    entry.Hit.RuleId,
                    redactor.Redact(entry.Hit.File),
                    entry.Hit.Line,
                    redactor.Redact(messages[entry.Hit.RuleId])),
                entry.Mode,
                entry.Hit.Replacement))
            .ToList();

        // Step 8: unused suppressions, under --all only.
        var notices = filtered.Notices.ToList();
        IReadOnlyList<UnusedSuppression> unused = [];
        if (request.FindUnusedSuppressions)
        {
            var scanned = request.Files
                .Where(file => request.Rules.Any(rule => RuleFileMatcher.For(rule.Check).Matches(file)))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var found = unusedSuppressions.Find(request.RepositoryRoot, scanned, request.Rules, hits);
            unused = found.Unused;
            notices.AddRange(found.Notices);
        }

        return Result<CheckRunResult>.Success(new CheckRunResult(reported, notices, unused, [.. running.Select(entry => entry.Rule.Id)]));
    }

    // Each rule's mode, lowered by its local demotion outside CI; a demotion never raises a mode (R-SEC-7).
    private async Task<Result<Dictionary<string, RuleMode>>> EffectiveModesAsync(
        IReadOnlyList<RuleFile> rules, bool ci, CancellationToken cancellationToken)
    {
        var modes = rules.ToDictionary(rule => rule.Id, rule => rule.Mode, StringComparer.Ordinal);
        if (ci || rules.All(rule => rule.Mode == RuleMode.Off))
        {
            return Result<Dictionary<string, RuleMode>>.Success(modes);
        }

        var demotions = await health.ListDemotionsAsync(cancellationToken).ConfigureAwait(false);
        if (!demotions.IsSuccess)
        {
            return Result<Dictionary<string, RuleMode>>.Failure(demotions.Error);
        }

        foreach (var demotion in demotions.Value)
        {
            if (modes.TryGetValue(demotion.RuleId, out var mode) && demotion.DemotedTo < mode)
            {
                modes[demotion.RuleId] = demotion.DemotedTo;
            }
        }

        return Result<Dictionary<string, RuleMode>>.Success(modes);
    }

    // The (rule, file, content hash) of every wrong or not_wanted mark in the files that have hits.
    private async Task<Result<HashSet<(string, string, string)>>> MarksAsync(IReadOnlyList<KeyedHit> keyed, CancellationToken cancellationToken)
    {
        var marks = new HashSet<(string, string, string)>();
        foreach (var file in keyed.Select(key => key.Hit.File).Distinct(StringComparer.Ordinal))
        {
            var listed = await violations.ListMarkedAsync(redactor.Redact(file), cancellationToken).ConfigureAwait(false);
            if (!listed.IsSuccess)
            {
                return Result<HashSet<(string, string, string)>>.Failure(listed.Error);
            }

            marks.UnionWith(listed.Value.Select(mark => (mark.RuleId, file, mark.ContentHash)));
        }

        return Result<HashSet<(string, string, string)>>.Success(marks);
    }

    // Records the kept hits (open) and the suppressed ones (with their reason) in one transaction, then moves each stored
    // row that differs: a kept hit reopens a fixed, suppressed or bypassed row; a suppressed hit suppresses an open row.
    // Returns the stored rows in the order asked.
    private async Task<Result<IReadOnlyList<Violation>>> RecordAsync(
        CheckRunRequest request,
        IReadOnlyList<(KeyedHit Key, Redacted<string>? Reason)> asked,
        IReadOnlyDictionary<string, RuleMode> modes,
        CancellationToken cancellationToken)
    {
        if (asked.Count == 0)
        {
            return Result<IReadOnlyList<Violation>>.Success([]);
        }

        var models = await ModelsAsync(request, asked, cancellationToken).ConfigureAwait(false);
        if (!models.IsSuccess)
        {
            return Result<IReadOnlyList<Violation>>.Failure(models.Error);
        }

        var now = clock.UtcNow;
        var recorded = await violations.RecordAsync(
            [
                .. asked.Select((entry, i) => new NewViolation(
                    entry.Key.Hit.RuleId,
                    modes[entry.Key.Hit.RuleId],
                    models.Value[i],
                    request.Tool,
                    request.Source,
                    request.SessionId,
                    redactor.Redact(entry.Key.Hit.File),
                    entry.Key.Hit.Line,
                    entry.Key.ContentHash,
                    entry.Key.Occurrence,
                    now,
                    entry.Reason is null ? ViolationStatus.Open : ViolationStatus.Suppressed,
                    entry.Reason)),
            ],
            cancellationToken).ConfigureAwait(false);
        if (!recorded.IsSuccess)
        {
            return recorded;
        }

        var reopen = new List<long>();
        for (var i = 0; i < asked.Count; i++)
        {
            var row = recorded.Value[i];
            if (asked[i].Reason is { } reason)
            {
                if (row.Status == ViolationStatus.Open)
                {
                    var suppressed = await violations.TransitionAsync([row.Id], ViolationStatus.Suppressed, reason, cancellationToken).ConfigureAwait(false);
                    if (!suppressed.IsSuccess)
                    {
                        return Result<IReadOnlyList<Violation>>.Failure(suppressed.Error);
                    }
                }
            }
            else if (row.Status is ViolationStatus.Fixed or ViolationStatus.Suppressed or ViolationStatus.Bypassed)
            {
                reopen.Add(row.Id);
            }
        }

        var reopened = await violations.TransitionAsync(reopen, ViolationStatus.Open, null, cancellationToken).ConfigureAwait(false);
        return reopened.IsSuccess ? recorded : Result<IReadOnlyList<Violation>>.Failure(reopened.Error);
    }

    // The model of each asked hit (SPEC.md §7.9): the request's model, or with an attributor the model it gives for the hit,
    // asked with the redacted file and the line as its content hash read it.
    private async Task<Result<IReadOnlyList<Redacted<string>>>> ModelsAsync(
        CheckRunRequest request, IReadOnlyList<(KeyedHit Key, Redacted<string>? Reason)> asked, CancellationToken cancellationToken)
    {
        if (attributor is null)
        {
            return Result<IReadOnlyList<Redacted<string>>>.Success([.. asked.Select(_ => request.Model)]);
        }

        var sessionModel = request.SessionId is null ? null : request.Model.Value;
        var models = new List<Redacted<string>>(asked.Count);
        foreach (var (key, _) in asked)
        {
            var model = await attributor.AttributeAsync(
                new ModelAttributionInput(redactor.Redact(key.Hit.File), key.Line, sessionModel), cancellationToken).ConfigureAwait(false);
            if (!model.IsSuccess)
            {
                return Result<IReadOnlyList<Redacted<string>>>.Failure(model.Error);
            }

            models.Add(redactor.Redact(model.Value));
        }

        return Result<IReadOnlyList<Redacted<string>>>.Success(models);
    }

    // An open row of this source and session, in a checked file, of a rule that ran on that file, is fixed when no hit
    // before the filters has its rule, content hash and occurrence (DECISIONS W4-d T4.3 (1), T4.3-1 (ii)).
    private async Task<Result> MarkFixedAsync(
        CheckRunRequest request,
        IReadOnlyList<(RuleFile Rule, HashSet<string> Files)> running,
        IReadOnlyList<string> checkedFiles,
        IReadOnlyList<KeyedHit> keyed,
        CancellationToken cancellationToken)
    {
        var present = keyed.Select(key => (key.Hit.RuleId, key.Hit.File, key.ContentHash, key.Occurrence)).ToHashSet();
        var gone = new List<long>();
        foreach (var file in checkedFiles)
        {
            var open = await violations.ListOpenAsync(redactor.Redact(file), request.Source, request.SessionId, cancellationToken).ConfigureAwait(false);
            if (!open.IsSuccess)
            {
                return Result.Failure(open.Error);
            }

            gone.AddRange(open.Value
                .Where(row => running.Any(entry => entry.Rule.Id == row.RuleId && entry.Files.Contains(file))
                    && !present.Contains((row.RuleId, file, row.ContentHash, row.Occurrence)))
                .Select(row => row.Id));
        }

        var moved = await violations.TransitionAsync(gone, ViolationStatus.Fixed, null, cancellationToken).ConfigureAwait(false);
        return moved.IsSuccess ? Result.Success() : Result.Failure(moved.Error);
    }
}

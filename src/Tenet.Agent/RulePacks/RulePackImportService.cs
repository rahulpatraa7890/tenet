using Tenet.Agent.Generation;
using Tenet.Agent.Learning;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.RulePacks;

/// <summary>
/// <c>tenet rule import</c> (SPEC.md §7.20 steps 2–5; FR-25; DECISIONS P3-13): reads a rule pack, untrusted data, and
/// turns each rule that passes into a proposed candidate with origin imported, never a rule file. Per rule, in pack order:
/// a rule the format refused, a rule whose id appears more than once, and a rule with no valid case are refused; the
/// fields and cases are redacted and the redacted rule is what is checked and stored; the validation of §7.5 step 2 runs
/// once on the cases, then the fix validation of §7.19 step 2 against the valid cases, then the backtest, without C5. It
/// takes no LLM client, so it makes no LLM call and opens no network connection (R-SEC-14). A free id is chosen as in
/// <c>tenet learn</c>. A failure that is not the rule's (check engine, git, database) stops the run; candidates already
/// stored stay. It never approves a rule (AGENTS.md rule 12).
/// </summary>
public sealed class RulePackImportService
{
    private const string Repeated = "the id appears more than once in the pack.";
    private const string NoValidCase = "a rule needs at least one valid test case to be imported (DECISIONS P3-4 e).";
    private const string ChangedByRedaction = "the rule object changes under secret redaction, so it cannot be stored as validated.";
    private const string FixChangedByRedaction = "The fix changes under secret redaction.";

    private readonly IRulePackStore packs;
    private readonly IRuleFileStore ruleFiles;
    private readonly IRuleCandidateStore candidates;
    private readonly RuleValidationLadder ladder;
    private readonly FixValidator fixes;
    private readonly IBacktester backtester;
    private readonly IRedactor redactor;

    /// <summary>Creates the import over the pack store, the rule files, the candidate store and the checks it reuses.</summary>
    public RulePackImportService(
        IRulePackStore packs,
        IRuleFileStore ruleFiles,
        IRuleCandidateStore candidates,
        RuleValidationLadder ladder,
        FixValidator fixes,
        IBacktester backtester,
        IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(fixes);
        ArgumentNullException.ThrowIfNull(backtester);
        ArgumentNullException.ThrowIfNull(redactor);
        this.packs = packs;
        this.ruleFiles = ruleFiles;
        this.candidates = candidates;
        this.ladder = ladder;
        this.fixes = fixes;
        this.backtester = backtester;
        this.redactor = redactor;
    }

    /// <summary>
    /// Imports the pack at the full path <paramref name="path"/>. Fails, storing nothing, when the pack cannot be read,
    /// the rules folder cannot be read or the proposed candidates cannot be listed; a later failure is in the result.
    /// </summary>
    public async Task<Result<RulePackImport>> ImportAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var read = await packs.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        if (!read.IsSuccess)
        {
            return Result<RulePackImport>.Failure(read.Error);
        }

        var taken = await TakenIdsAsync(cancellationToken).ConfigureAwait(false);
        if (!taken.IsSuccess)
        {
            return Result<RulePackImport>.Failure(taken.Error);
        }

        var pack = read.Value;
        var repeated = pack.Entries
            .Select(entry => entry.RuleId)
            .OfType<string>()
            .GroupBy(id => id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);
        var items = new List<RulePackImportItem>();
        foreach (var entry in pack.Entries)
        {
            var item = await ImportEntryAsync(pack.Name, entry, repeated, taken.Value, cancellationToken).ConfigureAwait(false);
            if (!item.IsSuccess)
            {
                return Result<RulePackImport>.Success(new RulePackImport(pack.Name, items, item.Error));
            }

            items.Add(item.Value);
        }

        return Result<RulePackImport>.Success(new RulePackImport(pack.Name, items, null));
    }

    // DECISIONS P3-13 (8): the ids of the rule files (those that load and those that do not but have a valid name) and of
    // the proposed candidates; the ids given in this import are added as they are given.
    private async Task<Result<HashSet<string>>> TakenIdsAsync(CancellationToken cancellationToken)
    {
        var files = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!files.IsSuccess)
        {
            return Result<HashSet<string>>.Failure(files.Error);
        }

        var proposed = await candidates.ListProposedAsync(cancellationToken).ConfigureAwait(false);
        if (!proposed.IsSuccess)
        {
            return Result<HashSet<string>>.Failure(proposed.Error);
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);
        taken.UnionWith(files.Value.Rules.Select(file => file.Id));
        taken.UnionWith(files.Value.Failures.Select(failure => failure.RuleId).OfType<string>());
        taken.UnionWith(proposed.Value.Select(candidate => candidate.RuleId));
        return Result<HashSet<string>>.Success(taken);
    }

    private async Task<Result<RulePackImportItem>> ImportEntryAsync(
        string packName, RulePackEntry entry, IReadOnlySet<string> repeated, HashSet<string> taken, CancellationToken cancellationToken)
    {
        var refusal = entry.Problem
            ?? (entry.RuleId is { } id && repeated.Contains(id) ? Repeated : null)
            ?? (entry.Rule is { Valid.Count: 0 } ? NoValidCase : null);
        if (refusal is not null || entry.Rule is not { } rule)
        {
            return Refused(entry, refusal ?? NoValidCase);
        }

        var redacted = RedactedRule.Of(rule, redactor);
        if (redacted.CheckBody.Value != rule.Check.Rule.GetRawText())
        {
            return Refused(entry, ChangedByRedaction);
        }

        var candidate = redacted.Candidate(fix: null);
        var validated = await ladder.RunAsync(candidate, [.. redacted.Invalid, .. redacted.Valid], cancellationToken).ConfigureAwait(false);
        if (!validated.IsSuccess)
        {
            return Result<RulePackImportItem>.Failure(validated.Error);
        }

        if (validated.Value.Check is not { } check)
        {
            return Refused(entry, validated.Value.Reason!);
        }

        var fixReason = await FixReasonAsync(rule, redacted, check, cancellationToken).ConfigureAwait(false);
        if (!fixReason.IsSuccess)
        {
            return Result<RulePackImportItem>.Failure(fixReason.Error);
        }

        var evidence = await backtester.RunAsync(check, cancellationToken).ConfigureAwait(false);
        if (!evidence.IsSuccess)
        {
            return Result<RulePackImportItem>.Failure(evidence.Error);
        }

        var ruleId = UniqueRuleId.Choose(rule.Id, taken);
        var stored = await candidates.AddAsync(
            NewRuleCandidate.Imported(
                redacted.Rule(ruleId, fixReason.Value is { } reason ? redactor.Redact(reason) : null), redacted.Examples, packName, rule.Id, BacktestEvidenceJson.Serialize(evidence.Value, redactor)),
            cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result<RulePackImportItem>.Failure(stored.Error);
        }

        taken.Add(ruleId);
        return Result<RulePackImportItem>.Success(new RulePackImportItem(entry.Position, rule.Id, stored.Value, ruleId, null, fixReason.Value));
    }

    // SPEC.md §7.19 step 2 for an imported rule: null when there is no fix or it passes, otherwise why it is dropped.
    private async Task<Result<string?>> FixReasonAsync(PackedRule rule, RedactedRule redacted, RuleCheck check, CancellationToken cancellationToken)
    {
        if (rule.Fix is not { } fix)
        {
            return Result<string?>.Success(null);
        }

        if (redacted.Fix!.Value != fix)
        {
            return Result<string?>.Success(FixChangedByRedaction);
        }

        return await fixes.ValidateWithValidCasesAsync(redacted.Candidate(fix), check, redacted.Invalid, redacted.Valid, cancellationToken)
            .ConfigureAwait(false);
    }

    private static Result<RulePackImportItem> Refused(RulePackEntry entry, string reason) =>
        Result<RulePackImportItem>.Success(new RulePackImportItem(entry.Position, entry.RuleId, null, null, reason, null));
}

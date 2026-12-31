using Tenet.Core.Checks;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Time;

namespace Tenet.Checks.RulePacks;

/// <summary>
/// <c>tenet rule export</c> (SPEC.md §7.20 step 1; FR-25; DECISIONS P3-13 (1)–(3)): writes approved rules and their test
/// cases to the pack the developer named, all or nothing. The pack name is the file name without its extension; the
/// rules are written in ordinal id order, a repeated id once, every mode included. The mode, approval, backtest and
/// origin stay in this repository. Every text, glob and case is redacted again (§8); a rule object that would change under
/// redaction is refused rather than changed. A rule with no valid case is written with a warning, because import refuses
/// it. It never changes a rule file.
/// </summary>
public sealed class RulePackExporter
{
    private readonly IRuleFileStore ruleFiles;
    private readonly IRulePackStore packs;
    private readonly IRedactor redactor;
    private readonly IClock clock;

    /// <summary>Creates the export over the rule files, the pack store, the redactor and the clock.</summary>
    public RulePackExporter(IRuleFileStore ruleFiles, IRulePackStore packs, IRedactor redactor, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        this.ruleFiles = ruleFiles;
        this.packs = packs;
        this.redactor = redactor;
        this.clock = clock;
    }

    /// <summary>
    /// Writes the rules <paramref name="ruleIds"/> to the full path <paramref name="outPath"/>. KeyFormatInvalid for an id
    /// or a pack name that is not a slug (a usage error); otherwise the first problem found, and nothing is written.
    /// </summary>
    public async Task<Result<RulePackExport>> ExportAsync(IReadOnlyList<string> ruleIds, string outPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(outPath);
        var name = Path.GetFileNameWithoutExtension(outPath);
        if (!RuleId.IsValid(name))
        {
            return Failure(new Error(
                ErrorCode.KeyFormatInvalid,
                "the pack name is the --out file name without its extension, and it must be a slug of lowercase letters, digits and single dashes, at most 64 characters, not only digits and not a Windows device name."));
        }

        if (ruleIds.Count == 0 || !ruleIds.All(RuleId.IsValid))
        {
            return Failure(new Error(ErrorCode.KeyFormatInvalid, "every rule id must be a slug of lowercase letters, digits and single dashes."));
        }

        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Failure(loaded.Error);
        }

        var rules = new List<PackedRule>();
        var warnings = new List<string>();
        foreach (var id in ruleIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var packed = await PackAsync(id, loaded.Value, cancellationToken).ConfigureAwait(false);
            if (!packed.IsSuccess)
            {
                return Failure(packed.Error);
            }

            rules.Add(packed.Value);
            if (packed.Value.Valid.Count == 0)
            {
                warnings.Add($"rule {id} has no valid test case; tenet rule import refuses such a rule until one is added.");
            }
        }

        var pack = new RulePack(name, DateOnly.FromDateTime(clock.UtcNow.UtcDateTime), rules);
        var written = await packs.WriteAsync(outPath, pack, cancellationToken).ConfigureAwait(false);
        return written.IsSuccess
            ? Result<RulePackExport>.Success(new RulePackExport(name, rules.Count, warnings))
            : Failure(written.Error);
    }

    // One approved rule with its test cases, redacted (SPEC.md §5.8, §8).
    private async Task<Result<PackedRule>> PackAsync(string id, RuleFileSet loaded, CancellationToken cancellationToken)
    {
        if (loaded.Rules.FirstOrDefault(rule => rule.Id == id) is not { } rule)
        {
            return Result<PackedRule>.Failure(loaded.Failures.FirstOrDefault(failure => failure.RuleId == id) is { } failure
                ? failure.Error
                : new Error(ErrorCode.FileNotFound, $"no approved rule has the id {id}."));
        }

        var tests = await ruleFiles.LoadTestsAsync(id, cancellationToken).ConfigureAwait(false);
        if (!tests.IsSuccess)
        {
            return Result<PackedRule>.Failure(tests.Error);
        }

        if (tests.Value is not { } cases)
        {
            return Result<PackedRule>.Failure(new Error(
                ErrorCode.FileNotFound, $"rule {id} has no rule test file .tenet/rules/tests/{id}.test.yml; a pack carries each rule's tests."));
        }

        var ruleObject = rule.Check.Rule.GetRawText();
        if (redactor.Redact(ruleObject).Value != ruleObject)
        {
            return Result<PackedRule>.Failure(new Error(
                ErrorCode.ConfigInvalid, $"rule {id}: its check.rule changes under secret redaction, so it is not exported."));
        }

        return Result<PackedRule>.Success(new PackedRule(
            id,
            Redact(rule.Summary),
            Redact(rule.Rationale),
            rule.Check with { Files = [.. rule.Check.Files.Select(Redact)] },
            rule.Fix is { } fix ? Redact(fix) : null,
            Redact(rule.Message),
            [.. cases.Valid.Select(Redact)],
            [.. cases.Invalid.Select(Redact)]));
    }

    private string Redact(string text) => redactor.Redact(text).Value;

    private static Result<RulePackExport> Failure(Error error) => Result<RulePackExport>.Failure(error);
}

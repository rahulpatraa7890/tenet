using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Checks a generated candidate's rule fields with exactly the rules of a rule file (SPEC.md §5.3, §7.5 step 2;
/// DECISIONS P3-5 c): the id, the text fields (with the fix, <c>check.fix</c>, when there is one; SPEC.md §7.19), the
/// language, the globs, and the rule object, data only. The rule object is YAML text with no anchor, alias or tag; it
/// sits three levels deep in a rule file, so it may nest <see cref="MaxRuleDepth"/> levels on its own. Errors are RuleInvalid and name a field or a position, never a value.
/// </summary>
public sealed class CandidateRuleParser : ICandidateRuleParser
{
    // The root mapping and `check` hold the rule object in a rule file (SPEC.md §5.3).
    private const int MaxRuleDepth = RuleFileLimits.MaxNestingDepth - 2;

    private const string NotOneMapping =
        "the rule object must be exactly one YAML document, a mapping of ast-grep rule keys such as 'pattern' or 'kind'.";

    /// <inheritdoc />
    public Result<RuleCheck> Parse(CandidateRuleText candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var label = RuleFileLabel.ForCandidate();

        var problem = !RuleId.IsValid(candidate.RuleId)
                ? "'id' must be a slug of lowercase letters, digits and single dashes, at most 64 characters, not only digits, not a Windows device name."
                : null;
        problem ??= Field("summary", RuleTextRules.OneLine(RuleFileLimits.MaxSummary)(candidate.Summary));
        problem ??= Field("rationale", RuleTextRules.LongText(RuleFileLimits.MaxRationale)(candidate.Rationale));
        problem ??= AstGrepLanguages.Names.Contains(candidate.Language, StringComparer.Ordinal)
            ? null
            : "'language' must be one of ast-grep's built-in languages, by its canonical lowercase name.";
        problem ??= candidate.Files.Count is 0 or > RuleFileLimits.MaxGlobs
            ? FormattableString.Invariant($"'files' must be a list of 1 to {RuleFileLimits.MaxGlobs} entries.")
            : candidate.Files.Select(RuleGlobs.Check).FirstOrDefault(found => found is not null) is { } glob ? Field("files", glob) : null;
        problem ??= Field("message", RuleTextRules.LongText(RuleFileLimits.MaxMessage)(candidate.Message));
        problem ??= candidate.Fix is { } fix ? Field("fix", RuleTextRules.LongText(RuleFileLimits.MaxFix)(fix)) : null;
        if (problem is not null)
        {
            return Result<RuleCheck>.Failure(label.Invalid(problem));
        }

        if (candidate.RuleYaml.Length > RuleFileLimits.MaxRuleObjectLength)
        {
            return Result<RuleCheck>.Failure(label.Invalid(FormattableString.Invariant(
                $"the rule object must be at most {RuleFileLimits.MaxRuleObjectLength} characters.")));
        }

        var document = RuleYamlDocument.Load(candidate.RuleYaml, label, MaxRuleDepth, NotOneMapping);
        if (!document.IsSuccess)
        {
            return Result<RuleCheck>.Failure(document.Error);
        }

        if (RuleObjectSchema.Check(document.Value, label) is { } invalid)
        {
            return Result<RuleCheck>.Failure(invalid);
        }

        var rule = RuleObjectJson.ToJson(document.Value, label);
        return rule.IsSuccess
            ? Result<RuleCheck>.Success(new RuleCheck(candidate.RuleId, candidate.Language, [.. candidate.Files], rule.Value))
            : Result<RuleCheck>.Failure(rule.Error);
    }

    private static string? Field(string name, string? problem) => problem is null ? null : $"'{name}' {problem}";
}

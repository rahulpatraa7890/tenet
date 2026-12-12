using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Checks.Conflicts;

/// <summary>
/// The conflict check of SPEC.md §7.7 over the rule files and a check engine (DECISIONS P3-8): only rules of the
/// candidate's language run, because a rule of another language never checks the candidate's files, and the engine parses
/// a snippet in one language only.
/// </summary>
public sealed class RuleConflictChecker(IRuleFileStore ruleFiles, ICheckEngine engine) : IRuleConflictChecker
{
    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<RuleConflict>>> FindAsync(
        string language,
        IReadOnlyList<Redacted<string>> validExamples,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(validExamples);

        // A name that is not canonical would match no rule and pass silently; the value is not echoed (R-ERR-5).
        if (!AstGrepLanguages.Names.Contains(language, StringComparer.Ordinal))
        {
            return Result<IReadOnlyList<RuleConflict>>.Failure(new Error(
                ErrorCode.RuleInvalid, "The candidate's language is not one of ast-grep's language names, so it cannot be checked for conflicts."));
        }

        if (validExamples.Count == 0)
        {
            return Result<IReadOnlyList<RuleConflict>>.Success([]);
        }

        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<IReadOnlyList<RuleConflict>>.Failure(loaded.Error);
        }

        // Rule files that did not load are not enforced (SPEC.md §5.3), so they cannot conflict.
        var rules = loaded.Value.Rules
            .Where(rule => rule.Mode != RuleMode.Off && string.Equals(rule.Check.Language, language, StringComparison.Ordinal))
            .Select(rule => rule.Check)
            .ToList();
        if (rules.Count == 0)
        {
            return Result<IReadOnlyList<RuleConflict>>.Success([]);
        }

        var conflicts = new List<RuleConflict>();
        for (var index = 0; index < validExamples.Count; index++)
        {
            var hits = await engine.RunOnSnippetAsync(rules, validExamples[index].Value, cancellationToken).ConfigureAwait(false);
            if (!hits.IsSuccess)
            {
                return Result<IReadOnlyList<RuleConflict>>.Failure(hits.Error);
            }

            conflicts.AddRange(hits.Value.Select(hit => new RuleConflict(hit.RuleId, index, hit.Line)));
        }

        return Result<IReadOnlyList<RuleConflict>>.Success(
        [
            .. conflicts
                .OrderBy(conflict => conflict.ExampleIndex)
                .ThenBy(conflict => conflict.Line)
                .ThenBy(conflict => conflict.RuleId, StringComparer.Ordinal),
        ]);
    }
}

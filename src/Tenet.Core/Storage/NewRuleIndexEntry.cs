using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// One row for the <c>rules</c> index (ARCHITECTURE.md §5). Its text is redacted (R-SEC-1); the id and the origin kinds
/// are plain keys the store checks by format. The check path is built from the id by the store.
/// </summary>
public sealed record NewRuleIndexEntry(
    string Id,
    Redacted<string> Summary,
    string CreatedFrom,
    Redacted<string> ApprovedBy,
    DateOnly ApprovedAt,
    RuleMode Mode)
{
    /// <summary>
    /// The row for a rule that loaded: <c>created_from</c> is its <c>learned_from</c> kinds in file order without
    /// repeats, comma-joined (DECISIONS P3-1 k).
    /// </summary>
    public static NewRuleIndexEntry From(RuleFile rule, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(redactor);
        return new NewRuleIndexEntry(
            rule.Id,
            redactor.Redact(rule.Summary),
            string.Join(',', rule.LearnedFrom.Select(origin => origin.Kind).Distinct(StringComparer.Ordinal)),
            redactor.Redact(rule.ApprovedBy),
            rule.ApprovedAt,
            rule.Mode);
    }
}

namespace Tenet.Core.Domain;

/// <summary>An approved check, indexed from its file <c>.tenet/rules/&lt;id&gt;.yml</c> (the file is the source of truth).</summary>
public sealed record Rule(
    string Id,
    string Summary,
    string CheckPath,
    string CreatedFrom,
    string ApprovedBy,
    DateOnly ApprovedAt,
    RuleMode Mode);

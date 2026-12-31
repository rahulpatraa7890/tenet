using System.Globalization;
using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// A local demotion that rule health has just applied (SPEC.md §7.12): the rule, the mode it now runs in on this machine,
/// and the false alarms over the reported violations that caused it. <see cref="Text"/> is the line shown on
/// developer-facing outputs only (pre-commit, <c>tenet check</c>, <c>tenet wrong</c>), never to a model
/// (DECISIONS W4-f T4.10-5).
/// </summary>
public sealed record RuleDemotionNotice(string RuleId, RuleMode DemotedTo, int FalseAlarms, int Reported)
{
    /// <summary><c>tenet: rule &lt;id&gt; demoted locally to &lt;mode&gt; (false alarms &lt;f&gt;/&lt;r&gt;); see tenet review</c>.</summary>
    public string Text => $"tenet: {Message}";

    /// <summary><see cref="Text"/> without its <c>tenet: </c> prefix, for an output that adds the prefix itself (pre-commit's notes).</summary>
    public string Message => string.Create(
        CultureInfo.InvariantCulture,
        $"rule {RuleId} demoted locally to {RuleModes.ToText(DemotedTo)} (false alarms {FalseAlarms}/{Reported}); see tenet review");
}

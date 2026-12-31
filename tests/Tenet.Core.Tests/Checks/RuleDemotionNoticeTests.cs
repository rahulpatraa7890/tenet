using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Core.Tests.Checks;

// DECISIONS W4-f T4.10-5: the exact line shown on developer-facing outputs when rule health demotes a rule.
public sealed class RuleDemotionNoticeTests
{
    [Fact]
    public void FR17_TheNotice_NamesTheRuleTheModeAndTheNumbers() =>
        Assert.Equal(
            "tenet: rule no-db demoted locally to shadow (false alarms 3/12); see tenet review",
            new RuleDemotionNotice("no-db", RuleMode.Shadow, 3, 12).Text);

    // Review F3: the line without its "tenet: " prefix, for an output that adds the prefix itself (pre-commit's notes).
    [Fact]
    public void FR17_TheMessage_IsTheNoticeWithoutItsPrefix() =>
        Assert.Equal(
            "rule no-db demoted locally to shadow (false alarms 3/12); see tenet review",
            new RuleDemotionNotice("no-db", RuleMode.Shadow, 3, 12).Message);
}

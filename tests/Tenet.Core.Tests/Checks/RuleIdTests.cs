using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Core.Tests.Checks;

// SPEC.md §5.3 (DECISIONS P3-1 f): a rule id is a slug of at most 64 characters and never a Windows device name, because
// it becomes the file name `<id>.yml`, and never only digits (DECISIONS G3-b), because `tenet backtest` reads an argument
// of only digits as a candidate id.
public sealed class RuleIdTests
{
    [Theory]
    [InlineData("db-via-repository")]
    [InlineData("a")]
    [InlineData("no-console-log-2")]
    [InlineData("2024-2")]
    [InlineData("v2")]
    [InlineData("0a")]
    [InlineData("console")]
    [InlineData("com10")]
    public void FR19_ASlug_IsAValidRuleId(string id) => Assert.True(RuleId.IsValid(id));

    [Theory]
    [InlineData("")]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("Db-Via")]
    [InlineData("-a")]
    [InlineData("a-")]
    [InlineData("a--b")]
    [InlineData("a_b")]
    [InlineData("a.b")]
    [InlineData("a b")]
    [InlineData("é")]
    [InlineData("con")]
    [InlineData("prn")]
    [InlineData("aux")]
    [InlineData("nul")]
    [InlineData("com1")]
    [InlineData("com9")]
    [InlineData("lpt1")]
    [InlineData("lpt9")]
    [InlineData("0")]
    [InlineData("123")]
    [InlineData("2024")]
    public void FR19_AnythingElse_IsNotARuleId(string id) => Assert.False(RuleId.IsValid(id));

    [Fact]
    public void FR19_ARuleId_IsAtMost64Characters()
    {
        Assert.True(RuleId.IsValid(new string('a', 64)));
        Assert.False(RuleId.IsValid(new string('a', 65)));
    }

    [Theory]
    [InlineData(RuleMode.Off, "off")]
    [InlineData(RuleMode.Shadow, "shadow")]
    [InlineData(RuleMode.Warn, "warn")]
    [InlineData(RuleMode.Block, "block")]
    public void ModeTexts_RoundTrip(RuleMode mode, string text)
    {
        Assert.Equal(text, RuleModes.ToText(mode));
        Assert.Equal(mode, RuleModes.Parse(text));
    }

    [Theory]
    [InlineData("Warn")]
    [InlineData("enforce")]
    [InlineData("")]
    public void AnUnknownModeText_IsNotAMode(string text) => Assert.Null(RuleModes.Parse(text));
}

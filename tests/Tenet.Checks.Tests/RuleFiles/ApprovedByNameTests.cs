using Tenet.Checks.RuleFiles;

namespace Tenet.Checks.Tests.RuleFiles;

// SPEC.md §5.3, §7.7 (DECISIONS P3-9 (c)): git's user.name becomes approved_by only when a rule file can hold it: one
// line of 1 to 200 characters with no control or format character.
public sealed class ApprovedByNameTests
{
    [Theory]
    [InlineData("Ann Example")]
    [InlineData("Ännä Ünlü 李")]
    [InlineData("a")]
    public void FR09_AOneLineName_IsAccepted(string name) => Assert.True(ApprovedByName.IsValid(name));

    [Fact]
    public void FR09_TwoHundredCharacters_AreAccepted_TwoHundredAndOneAreNot()
    {
        Assert.True(ApprovedByName.IsValid(new string('a', 200)));
        Assert.False(ApprovedByName.IsValid(new string('a', 201)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ann\nBob")]
    [InlineData("Ann\tB")]
    [InlineData("Ann\u001b[31m")]
    [InlineData("Ann\u2028")]
    [InlineData("Ann\u202EevilB")]
    [InlineData("Ann\u200B")]
    [InlineData("Ann\uE000")]
    public void FR09_ANameARuleFileCannotHold_IsRefused(string name) => Assert.False(ApprovedByName.IsValid(name));

    // A lone surrogate cannot go through InlineData: the test data's serialization turns it into U+FFFD.
    [Fact]
    public void FR09_ANameWithALoneSurrogate_IsRefused() => Assert.False(ApprovedByName.IsValid("Ann" + '\uD800'));
}

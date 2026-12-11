using Tenet.Agent.Corrections;

namespace Tenet.Agent.Tests.Corrections;

// SPEC.md §9 C1 row; DECISIONS P2-14: the first learning.max_correction_lines lines, then at most 4,000 characters.
public sealed class C1InputCutTests
{
    [Theory]
    [InlineData("a\nb\nc", 3, "a\nb\nc")]
    [InlineData("a\nb\nc\n", 3, "a\nb\nc\n")]
    [InlineData("a\nb\nc\nd", 2, "a\nb")]
    public void FR05_KeepsTheFirstLines(string text, int maxLines, string expected) =>
        Assert.Equal(expected, C1InputCut.Cut(text, maxLines));

    [Fact]
    public void FR05_KeepsAtMost4000Characters_AndNeverSplitsASurrogatePair()
    {
        Assert.Equal(new string('x', 4000), C1InputCut.Cut(new string('x', 4500), 40));

        var text = new string('x', 3999) + "\U0001F600" + "tail";

        Assert.Equal(new string('x', 3999), C1InputCut.Cut(text, 40));
    }
}

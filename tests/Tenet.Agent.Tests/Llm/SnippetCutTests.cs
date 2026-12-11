using Tenet.Agent.Llm;

namespace Tenet.Agent.Tests.Llm;

// DECISIONS P2-14, P2-31: the first learning.max_correction_lines lines, then the first 4,000 characters.
public sealed class SnippetCutTests
{
    [Theory]
    [InlineData("a\nb\nc", 2, "a\nb")]
    [InlineData("a\nb\nc", 3, "a\nb\nc")]
    [InlineData("a\nb\n", 5, "a\nb\n")]
    [InlineData("a", 1, "a")]
    [InlineData("", 1, "")]
    [InlineData("a\r\nb\r\nc", 2, "a\nb")]
    [InlineData("a\rb\rc", 2, "a\nb")]
    [InlineData("a\r\nb", 5, "a\nb")]
    public void Cut_KeepsTheFirstLines(string text, int maxLines, string expected)
    {
        Assert.Equal(expected, SnippetCut.Cut(text, maxLines));
    }

    [Fact]
    public void Cut_KeepsAtMost4000Characters()
    {
        Assert.Equal(new string('x', 4000), SnippetCut.Cut(new string('x', 4001), 40));
    }

    [Fact]
    public void Cut_NeverSplitsASurrogatePair()
    {
        var text = new string('x', 3999) + "\U0001F600" + "tail";

        Assert.Equal(new string('x', 3999), SnippetCut.Cut(text, 40));
    }
}

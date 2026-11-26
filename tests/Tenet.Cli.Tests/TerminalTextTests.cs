namespace Tenet.Cli.Tests;

// Text from a repository can reach the terminal inside a message (a path, a git error). Control characters in it could
// move the cursor, recolour the screen or start a forged line, so the CLI prints them as visible escapes (T1.16 review).
public sealed class TerminalTextTests
{
    [Theory]
    [InlineData("\u001b[31mred", "\\x1B[31mred")]
    [InlineData("one\ntwo", "one\\x0Atwo")]
    [InlineData("a\rb", "a\\x0Db")]
    [InlineData("bell\u0007", "bell\\x07")]
    [InlineData("del\u007f", "del\\x7F")]
    [InlineData("csi\u009b2J", "csi\\x9B2J")]
    public void ControlCharacters_ArePrintedAsVisibleEscapes(string text, string expected)
    {
        Assert.Equal(expected, TerminalText.Escape(text));
    }

    [Theory]
    [InlineData("plain text: `tenet init`.")]
    [InlineData("C:\\Users\\Zoë\\repo")]
    [InlineData("Erklärend — 日本")]
    public void OrdinaryText_IsUnchanged(string text)
    {
        Assert.Same(text, TerminalText.Escape(text));
    }
}

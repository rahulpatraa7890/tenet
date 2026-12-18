using System.Text.RegularExpressions;
using Tenet.Core.Text;

namespace Tenet.Core.Tests.Text;

// Text from a repository can reach the terminal inside a message (a path, a git error). Control characters in it could
// move the cursor, recolour the screen or start a forged line, so the CLI prints them as visible escapes (T1.16 review).
// In the cases below <XXXX> stands for the character U+XXXX, so no invisible character is written in this file.
public sealed class TerminalTextTests
{
    [Theory]
    [InlineData("<1B>[31mred", "\\x1B[31mred")]
    [InlineData("one<0A>two", "one\\x0Atwo")]
    [InlineData("a<0D>b", "a\\x0Db")]
    [InlineData("bell<07>", "bell\\x07")]
    [InlineData("del<7F>", "del\\x7F")]
    [InlineData("csi<9B>2J", "csi\\x9B2J")]
    public void ControlCharacters_ArePrintedAsVisibleEscapes(string text, string expected)
    {
        Assert.Equal(expected, TerminalText.Escape(Decode(text)));
    }

    // Invisible format characters can reorder or hide text on screen (bidi overrides, zero-width characters), and the
    // line and paragraph separators can break a line; they are printed as \u{XXXX}.
    [Theory]
    [InlineData("a<202E>b", "a\\u{202E}b")]
    [InlineData("<202A><202B><202C><202D>", "\\u{202A}\\u{202B}\\u{202C}\\u{202D}")]
    [InlineData("x<2066>y<2067>z<2068>w<2069>", "x\\u{2066}y\\u{2067}z\\u{2068}w\\u{2069}")]
    [InlineData("zero<200B>width<200D><FEFF>", "zero\\u{200B}width\\u{200D}\\u{FEFF}")]
    [InlineData("line<2028>para<2029>", "line\\u{2028}para\\u{2029}")]
    [InlineData("tag<E0041>", "tag\\u{E0041}")]
    [InlineData("<1B><202E>", "\\x1B\\u{202E}")]
    public void FormatCharactersAndSeparators_ArePrintedAsVisibleEscapes(string text, string expected)
    {
        Assert.Equal(expected, TerminalText.Escape(Decode(text)));
    }

    [Theory]
    [InlineData("plain text: `tenet init`.")]
    [InlineData("C:\\Users\\Zo<EB>\\repo")]
    [InlineData("Erkl<E4>rend <2014> <65E5><672C>")]
    public void OrdinaryText_IsUnchanged(string text)
    {
        var decoded = Decode(text);

        Assert.Same(decoded, TerminalText.Escape(decoded));
    }

    private static string Decode(string text) =>
        Regex.Replace(text, "<([0-9A-F]+)>", match => char.ConvertFromUtf32(Convert.ToInt32(match.Groups[1].Value, 16)));
}

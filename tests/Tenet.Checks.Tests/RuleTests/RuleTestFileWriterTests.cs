using Tenet.Checks.RuleTests;

namespace Tenet.Checks.Tests.RuleTests;

// SPEC.md §5.4: a written rule test file loads back as exactly the cases given, whatever the code looks like.
public sealed class RuleTestFileWriterTests
{
    public static TheoryData<string> TrickyCases =>
    [
        "import { db } from \"../db\";\n",
        "db.query(1);",
        "  indented\nline\n\n\n",
        "trailing space \nnext",
        "true",
        "42",
        "null",
        "- dash",
        "#not a comment",
        "a: b\n  c",
        "crlf\r\nline\r\n",
        "tab\tseparated\n",
        "'quoted' \"both\"",
        "\n\nleading blank lines",
        "ends without a line feed",
        "unicode é ü 中文 😀",
    ];

    [Theory]
    [MemberData(nameof(TrickyCases))]
    public void FR18_ACase_LoadsBackExactly(string code)
    {
        var text = RuleTestFileWriter.Write("a-rule", [code], [code]);

        var again = RuleTestFileParser.Parse(text, "a-rule");

        Assert.True(again.IsSuccess, again.IsSuccess ? null : again.Error.Message + "\n" + text);
        Assert.Equal([code], again.Value.Valid);
        Assert.Equal([code], again.Value.Invalid);
    }

    [Fact]
    public void FR18_TheFieldsAreWrittenInTheSpecOrder()
    {
        var text = RuleTestFileWriter.Write("a-rule", [], ["db.query(1);"]);

        Assert.StartsWith("id: a-rule\nvalid: []\ninvalid:\n", text, StringComparison.Ordinal);
    }
}

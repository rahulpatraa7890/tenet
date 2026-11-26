using System.Text.Json;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

// RedactedJson (SPEC.md §6, §7.1 step 6; owner decision 2026-11-26): a JSON object built only from redacted fields and
// never redacted a second time, because a pattern can match across field borders and corrupt the JSON.
public sealed class RedactedJsonTests
{
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    [Fact]
    public void Build_WritesEachFieldInOrder_AndNullAsJsonNull()
    {
        var json = new RedactedJson()
            .Add("model", redactor.Redact("claude-haiku-5-5"))
            .Add("replaced", null)
            .Add("written", redactor.Redact("let a;"))
            .Build();

        Assert.Equal("""{"model":"claude-haiku-5-5","replaced":null,"written":"let a;"}""", json.Value);
    }

    [Fact]
    public void Build_WithNoField_IsAnEmptyObject() => Assert.Equal("{}", new RedactedJson().Build().Value);

    // Review of T1.8 (B1): a URL at the end of one field and an @ at the start of the next made the connection-string
    // pattern match across the border once the whole JSON was redacted again, and the stored JSON no longer parsed.
    [Fact]
    public void FR15_Build_DoesNotRedactAgain_SoAPatternAcrossFieldsCannotCorruptTheJson()
    {
        var replaced = redactor.Redact("// see https://docs.example.com");
        var written = redactor.Redact("@Override\nvoid f() {}");

        var json = new RedactedJson().Add("replaced", replaced).Add("written", written).Build();

        var root = JsonDocument.Parse(json.Value).RootElement;
        Assert.Equal(replaced.Value, root.GetProperty("replaced").GetString());
        Assert.Equal(written.Value, root.GetProperty("written").GetString());
    }

    [Theory]
    [InlineData("quote \" and backslash \\")]
    [InlineData("line one\nline two\r\n\ttabbed")]
    [InlineData("control \u0001\u001f and delete \u007f")]
    [InlineData("unicode é ü 漢字 😀 and <html> & 'quotes'")]
    [InlineData("[REDACTED:anthropic-key] stays as it is")]
    public void Build_EscapesEveryValue_SoItRoundTripsExactly(string text)
    {
        var value = redactor.Redact(text);

        var json = new RedactedJson().Add("text", value).Build();

        Assert.Equal(value.Value, JsonDocument.Parse(json.Value).RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public void Add_TheSameNameTwice_IsABug()
    {
        var json = new RedactedJson().Add("text", redactor.Redact("a"));

        Assert.Throws<ArgumentException>(() => json.Add("text", redactor.Redact("b")));
    }

    // A tool input is JSON text whose strings hold escaped line breaks, so a secret found only at a line start is hidden
    // from a redactor that reads the raw text. Each string is decoded, redacted on its own, and written back.
    [Theory]
    [InlineData("""{"command":"cat <<EOF\npassword: Zq8xVb2nKp4\nEOF"}""")]
    [InlineData("""{"content":"A=1\nAPI_KEY=Zq8xVb2nKp4\n"}""")]
    [InlineData("""{"nested":{"list":["ok",{"deep":"x\npassword: Zq8xVb2nKp4"}]},"n":5,"b":true,"z":null}""")]
    public void FR15_RedactEachString_FindsSecretsAtLineStartsInsideJsonStrings(string inputJson)
    {
        var redacted = RedactedJson.RedactEachString(redactor, inputJson);

        Assert.DoesNotContain("Zq8xVb2nKp4", redacted.Value, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", redacted.Value, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(redacted.Value);
    }

    [Fact]
    public void RedactEachString_KeepsTheShapeAndEveryNonStringValue()
    {
        const string Input = """{"a":"plain","n":-1.5e3,"b":false,"z":null,"list":[1,"two",[]],"o":{}}""";

        var redacted = RedactedJson.RedactEachString(redactor, Input);

        Assert.Equal(Input, redacted.Value);
    }

    // Not JSON, or a string that cannot be decoded: the text is redacted as it is, so nothing is ever stored unredacted.
    [Theory]
    [InlineData("not json password=Zq8xVb2nKp4")]
    [InlineData("""{"lone":"\ud800","secret":"password=Zq8xVb2nKp4"}""")]
    public void FR15_RedactEachString_OnTextItCannotDecode_RedactsTheWholeText(string text)
    {
        var redacted = RedactedJson.RedactEachString(redactor, text);

        Assert.Equal(redactor.Redact(text).Value, redacted.Value);
        Assert.DoesNotContain("Zq8xVb2nKp4", redacted.Value, StringComparison.Ordinal);
    }
}

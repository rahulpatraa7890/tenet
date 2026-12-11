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

    // DECISIONS P2-2c, SPEC.md §7.1 step 6: an edit event records replace_all as a JSON boolean. A boolean carries no
    // text, so it has nothing to redact.
    [Fact]
    public void Build_WritesABooleanFieldAsJsonTrueOrFalse_InOrder()
    {
        var json = new RedactedJson()
            .Add("written", redactor.Redact("let a;"))
            .Add("replace_all", true)
            .Add("other_flag", false)
            .Build();

        Assert.Equal("""{"written":"let a;","replace_all":true,"other_flag":false}""", json.Value);
    }

    [Fact]
    public void Add_ABooleanUnderANameAlreadyAdded_IsABug()
    {
        var json = new RedactedJson().Add("replace_all", redactor.Redact("x"));

        Assert.Throws<ArgumentException>(() => json.Add("replace_all", true));
    }

    [Theory]
    [InlineData("Replace_all")]
    [InlineData("replace-all")]
    public void Add_ABooleanUnderANameThatIsNotAFixedIdentifier_IsABug(string name) =>
        Assert.Throws<ArgumentException>(() => new RedactedJson().Add(name, true));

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

    // Re-review of T1.8 (B2): a secret written as a JSON name and value is a secret only with its name, so each value is
    // also redacted together with its name, and when that finds a secret the whole value becomes the marker.
    [Theory]
    [InlineData("""{"api_key":"Zq8xVb2nKp4abcd"}""", """{"api_key":"[REDACTED:assignment]"}""")]
    [InlineData("""{"password":"Zq8xVb2nKp4abcd","user":"ann"}""", """{"password":"[REDACTED:assignment]","user":"ann"}""")]
    [InlineData("""{"password":"correcthorse"}""", """{"password":"[REDACTED:assignment]"}""")]
    [InlineData("""{"env":{"DB_PASSWORD":"Zq8xVb2nKp4abcd","PORT":"8080"}}""", """{"env":{"DB_PASSWORD":"[REDACTED:assignment]","PORT":"8080"}}""")]
    [InlineData("""{"env":{"SERVICE_CREDENTIALS":"Zq8xVb2nKp4abcd"}}""", """{"env":{"SERVICE_CREDENTIALS":"[REDACTED:assignment]"}}""")]
    [InlineData("""{"items":[{"name":"a","token":"Zq8xVb2nKp4abcd"}]}""", """{"items":[{"name":"a","token":"[REDACTED:assignment]"}]}""")]
    [InlineData("""{"passwords":["Zq8xVb2nKp4abcd",["Zq8xVb2nKp4efgh"]],"n":1}""", """{"passwords":["[REDACTED:assignment]",["[REDACTED:assignment]"]],"n":1}""")]
    [InlineData("""{"env":{"SIGNING_SALT":"Zq8xVb2nKp4abcd"}}""", """{"env":{"SIGNING_SALT":"[REDACTED:env-value]"}}""")]
    [InlineData("""{"list":[{"token":"Zq8xVb2nKp4abcd"},"plainword"]}""", """{"list":[{"token":"[REDACTED:assignment]"},"plainword"]}""")]
    public void FR15_RedactEachString_RedactsAValueThatIsASecretByItsName(string inputJson, string expected)
    {
        var redacted = RedactedJson.RedactEachString(redactor, inputJson);

        Assert.Equal(expected, redacted.Value);
    }

    [Theory]
    [InlineData("""{"command":"npm test","description":"Run the tests"}""")]
    [InlineData("""{"file_path":"C:/repo/src/a.ts","old_string":"var a;","new_string":"let a;"}""")]
    [InlineData("""{"pattern":"password","path":"src"}""")]
    [InlineData("""{"args":["--verbose","ls"],"token_count":{"value":"many"},"after":"done"}""")]
    public void RedactEachString_KeepsANormalValueUnderANormalNameReadable(string inputJson)
    {
        Assert.Equal(inputJson, RedactedJson.RedactEachString(redactor, inputJson).Value);
    }

    // Only the part a secret was found in by its own is replaced; the rest of a command stays readable.
    [Fact]
    public void RedactEachString_ASecretFoundInTheValueAlone_ReplacesOnlyThatSecret()
    {
        var key = "sk-" + "ant-api03-" + new string('Q', 40);

        var redacted = RedactedJson.RedactEachString(redactor, "{\"command\":\"curl -H 'x: " + key + "' https://x.invalid\"}");

        Assert.Equal("""{"command":"curl -H 'x: [REDACTED:anthropic-key]' https://x.invalid"}""", redacted.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Text")]
    [InlineData("1text")]
    [InlineData("file-path")]
    [InlineData("a b")]
    [InlineData("\"x\"")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefg")]
    public void Add_ANameThatIsNotAFixedIdentifier_IsABug(string name)
    {
        Assert.ThrowsAny<ArgumentException>(() => new RedactedJson().Add(name, redactor.Redact("x")));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("replaced")]
    [InlineData("before_hash")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdef")]
    public void Add_AFixedIdentifier_IsAccepted(string name)
    {
        Assert.Equal($"{{\"{name}\":\"x\"}}", new RedactedJson().Add(name, redactor.Redact("x")).Build().Value);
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

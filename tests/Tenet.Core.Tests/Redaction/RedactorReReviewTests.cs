using System.Globalization;
using Tenet.Core.Redaction;
using static Tenet.Core.Tests.Redaction.FakeSecret;

namespace Tenet.Core.Tests.Redaction;

// Re-review of T1.3: spaced connection-string passwords, long quoted secrets, CLI flags and query strings, and the
// short secret words 'pass' and 'auth'.
public sealed class RedactorReReviewTests
{
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    [Theory]
    [InlineData("Server=x;Password={0};Database=main")]
    [InlineData("Server=x; Pwd = {0}")]
    [InlineData("Password={0};Server=x")]
    public void FR15_KeyValuePasswordContainingSpaces_IsRedactedWhole(string format)
    {
        var password = "ab cd " + Filler(12) + "=";

        AssertRedacted(Format(format, password), password, RedactionKind.ConnectionString);
    }

    [Theory]
    [InlineData("{{\"client_secret\": \"{0}\"}}", RedactionKind.Assignment)]
    [InlineData("token = \"{0}\"", RedactionKind.Assignment)]
    [InlineData("password: '{0}'", RedactionKind.Assignment)]
    [InlineData("DB_PASS=\"{0}\"", RedactionKind.EnvValue)]
    [InlineData("Server=x;Password='{0}';", RedactionKind.ConnectionString)]
    public void FR15_QuotedSecretLongerThan1024Characters_IsRedacted(string format, string kind)
    {
        var secret = Filler(1500);

        AssertRedacted(Format(format, secret), secret, kind);
    }

    // Fail closed: a quoted value whose closing quote is missing (a truncated line) is redacted to the end of the line.
    [Theory]
    [InlineData("token = \"{0}\nnext line", RedactionKind.Assignment)]
    [InlineData("DB_PASS='{0}", RedactionKind.EnvValue)]
    [InlineData("Server=x;Password=\"{0}", RedactionKind.ConnectionString)]
    public void FR15_QuotedSecretWithoutItsClosingQuote_IsRedactedToTheEndOfTheLine(string format, string kind)
    {
        var secret = "v w " + Filler(20);

        AssertRedacted(Format(format, secret), secret, kind);
    }

    [Theory]
    [InlineData("mysql --password={0} -h db", "letmein")]
    [InlineData("deploy --token={0}", "abc")]
    [InlineData("tool -db-password={0}", "short1")]
    [InlineData("GET /login?password={0}&x=1", "hunter2")]
    [InlineData("https://api.example.com/v1?user=me&api_key={0}#top", "xyz")]
    public void FR15_SecretInACliFlagOrQueryString_IsRedactedWhateverItsLength(string format, string secret)
    {
        AssertRedacted(Format(format, secret), secret, RedactionKind.Assignment);
    }

    [Theory]
    [InlineData("mysql --password=$PASSWORD -h db")]
    [InlineData("deploy --token=${TOKEN}")]
    [InlineData("tool --password=$(cat pw.txt)")]
    [InlineData("GET /login?token=null&x=1")]
    public void FR15_PlaceholderInACliFlagOrQueryString_IsKept(string text)
    {
        Assert.Equal(text, redactor.Redact(text).Value);
    }

    [Theory]
    [InlineData("db_pass = \"{0}\"")]
    [InlineData("auth = \"{0}\"")]
    [InlineData("smtp-pass: \"{0}\"")]
    [InlineData("basic_auth_header = \"{0}\"")]
    public void FR15_PassAndAuthAsWholeNameParts_AreRedacted(string format)
    {
        var secret = "v" + Filler(12);

        AssertRedacted(Format(format, secret), secret, RedactionKind.Assignment);
    }

    // 'pass' and 'auth' count only as whole parts of a name, so names that merely contain them stay intact.
    [Theory]
    [InlineData("author = \"Jane Doe\"")]
    [InlineData("passenger_count = 12345678")]
    [InlineData("compass_heading = \"north-north-west\"")]
    [InlineData("bypass_cache = \"enabled-for-all\"")]
    [InlineData("authority_url = \"https://login.example.com\"")]
    [InlineData("primary_key_column = \"customer_id\"")]
    public void FR15_NamesThatOnlyContainPassOrAuth_AreKept(string line)
    {
        Assert.Equal(line, redactor.Redact(line).Value);
    }

    private static string Format(string format, string value) =>
        string.Format(CultureInfo.InvariantCulture, format, value);

    private void AssertRedacted(string text, string secret, string kind)
    {
        var result = redactor.Redact(text).Value;

        Assert.Equal(text.Replace(secret, $"[REDACTED:{kind}]", StringComparison.Ordinal), result);
    }
}

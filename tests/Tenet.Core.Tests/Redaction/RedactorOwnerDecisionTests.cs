using System.Globalization;
using Tenet.Core.Redaction;
using static Tenet.Core.Tests.Redaction.FakeSecret;

namespace Tenet.Core.Tests.Redaction;

// Owner decisions of 2026-11-25 on SPEC.md §8: (a) the colon form of a secret assignment, (b) which .env lines count.
public sealed class RedactorOwnerDecisionTests
{
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    // (a) A quoted value after a secret-named key is redacted anywhere: JSON, YAML, object literals.
    [Theory]
    [InlineData("{{\"password\": \"{0}\"}}")]
    [InlineData("{{ \"SecretAccessKey\": \"{0}\" }}")]
    [InlineData("password: \"{0}\"")]
    [InlineData("  aws_secret_access_key: '{0}'")]
    [InlineData("const options = {{ token: '{0}' }};")]
    public void FR15_ColonFormWithAQuotedValue_IsRedacted(string format)
    {
        var secret = "v" + Filler(30);

        AssertRedacted(Format(format, secret), secret, RedactionKind.Assignment);
    }

    // (a) An unquoted value is redacted when the key starts the line, as in YAML.
    [Theory]
    [InlineData("password: {0}")]
    [InlineData("secret: {0}")]
    [InlineData("  aws_secret_access_key: {0}")]
    [InlineData("db:\n  - password: {0}\n")]
    [InlineData("+  api_key: {0}")]
    public void FR15_ColonFormAtTheStartOfALine_IsRedacted(string format)
    {
        AssertRedacted(Format(format, "hunter2"), "hunter2", RedactionKind.Assignment);
    }

    [Fact]
    public void FR15_ColonFormAtTheStartOfALine_RedactsAShortValue()
    {
        AssertRedacted("secret: abc\nname: x\n", "abc", RedactionKind.Assignment);
    }

    // (a) TypeScript types and object literals with identifiers stay intact.
    [Theory]
    [InlineData("password?: string")]
    [InlineData("type Login = { token: string; password?: string };")]
    [InlineData("return { token: newToken };")]
    [InlineData("function login(user: string, token: string, password: string) {")]
    [InlineData("interface Session {\n  token: string;\n  password?: string;\n  secret: Secret;\n}")]
    [InlineData("const session = {\n  token: newToken,\n  secret: getSecret(),\n};")]
    [InlineData("tokens:\n  password: ${DB_PASSWORD}\n  token: null\n")]
    [InlineData("std::string token; a ? token : secret")]
    public void FR15_ColonFormInCode_IsKept(string text)
    {
        Assert.Equal(text, redactor.Redact(text).Value);
    }

    // (b) Keys that name a secret, with export, quotes, spaces around '=' and diff prefixes.
    [Theory]
    [InlineData("DB_PASS={0}")]
    [InlineData("API_KEY={0}")]
    [InlineData("AWS_SECRET_ACCESS_KEY={0}")]
    [InlineData("export GITHUB_TOKEN={0}")]
    [InlineData("SESSION_SALT = {0}")]
    [InlineData("JWT_SIGNATURE={0}")]
    [InlineData("TLS_CERT={0}")]
    [InlineData("BASIC_AUTH={0}")]
    [InlineData("SMTP_PWD={0}")]
    [InlineData("GOOGLE_CREDENTIALS={0}")]
    [InlineData("-PRIVATE_KEY={0}")]
    [InlineData("+ DB_PASSWD={0}")]
    public void FR15_EnvLineWithASecretKey_IsRedacted(string format)
    {
        var value = "v" + Filler(20);

        AssertRedacted(Format(format, value), value, RedactionKind.EnvValue);
    }

    [Theory]
    [InlineData("DB_PASS=\"{0}\"")]
    [InlineData("export API_KEY='{0}'")]
    [InlineData("SECRET_KEY = '{0}'")]
    public void FR15_QuotedEnvValueWithASecretKey_IsRedactedInsideTheQuotes(string format)
    {
        var value = "v w " + Filler(20);

        AssertRedacted(Format(format, value), value, RedactionKind.EnvValue);
    }

    [Theory]
    [InlineData("MAX_RETRIES=3")]
    [InlineData("NODE_ENV=production")]
    [InlineData("CC=gcc")]
    [InlineData("CFLAGS=-O2 -Wall")]
    [InlineData("PATH=/usr/local/bin:$PATH")]
    [InlineData("PORT=8080")]
    [InlineData("export DATABASE_HOST=db.internal")]
    [InlineData("KEYBOARD_LAYOUT=dvorak")]
    [InlineData("AUTHOR_NAME=someone")]
    [InlineData("MAX_TOKENS=4096")]
    [InlineData("DB_PASS=")]
    [InlineData("SECRET_KEY = os.environ[\"SECRET_KEY\"]")]
    [InlineData("API_KEY = load_key()")]
    [InlineData("DB_PASS=${DB_PASS}")]
    public void FR15_EnvLineWithoutASecretValue_IsKept(string line)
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

using Tenet.Core.Redaction;
using static Tenet.Core.Tests.Redaction.FakeSecret;

namespace Tenet.Core.Tests.Redaction;

// Secret formats of the SPEC.md §8 kinds that need their own sample, and forged markers that must not shield a secret.
public sealed class RedactorSecretFormatTests
{
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    [Fact]
    public void FR15_PgpPrivateKeyBlock_IsRedacted()
    {
        var block = Dashes("BEGIN PGP " + "PRIVATE KEY BLOCK") + "\n\n" + Filler(64) + "\n" +
            Dashes("END PGP " + "PRIVATE KEY BLOCK");

        AssertRedacted($"key:\n{block}\nafter", block, RedactionKind.PrivateKey);
    }

    [Fact]
    public void FR15_AwsSecretAccessKeyInCredentialsFile_IsRedacted()
    {
        var secret = Filler(40);

        AssertRedacted($"[default]\naws_secret_access_key = {secret}\n", secret, RedactionKind.Assignment);
    }

    [Theory]
    [InlineData("aws_secret_access_key = \"{0}\"")]
    [InlineData("private_key = \"{0}\"")]
    [InlineData("client_secret = '{0}'")]
    [InlineData("db_password = \"{0}\"")]
    [InlineData("password := \"{0}\"")]
    public void FR15_KeywordInsideALongerName_IsRedacted(string format)
    {
        var secret = "v" + Filler(30);

        AssertRedacted(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, secret), secret, RedactionKind.Assignment);
    }

    [Fact]
    public void FR15_SlackAppToken_IsRedacted()
    {
        var token = "xapp-1-" + "A0" + Filler(9) + "-" + Filler(30);

        AssertRedacted($"app token {token} end", token, RedactionKind.SlackToken);
    }

    [Fact]
    public void FR15_SlackWebhookUrl_IsRedacted()
    {
        var path = "T" + Filler(8) + "/B" + Filler(8) + "/" + Filler(24);

        AssertRedacted($"post to https://hooks.slack.com/services/{path} now", path, RedactionKind.SlackToken);
    }

    [Fact]
    public void FR15_StripeWebhookSecret_IsRedacted()
    {
        var secret = "whsec_" + Filler(32);

        AssertRedacted($"signing {secret} end", secret, RedactionKind.StripeKey);
    }

    [Theory]
    [InlineData("Authorization: Basic {0}")]
    [InlineData("Authorization: token {0}")]
    [InlineData("Authorization: Bearer {0}")]
    [InlineData("x-api-key: {0}")]
    [InlineData("X-Api-Key: {0}")]
    public void FR15_CredentialHeader_IsRedacted(string format)
    {
        // Ten characters: shorter than a bare bearer token needs, so the header itself must catch it.
        var credential = Filler(10);

        AssertRedacted(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, credential), credential, RedactionKind.AuthHeader);
    }

    [Fact]
    public void FR15_HeaderAfterARedactedBearerToken_IsNotRedactedAgain()
    {
        var token = Filler(32);

        var result = redactor.Redact($"Authorization: Bearer {token}").Value;

        Assert.Equal($"Authorization: Bearer [REDACTED:{RedactionKind.BearerToken}]", result);
    }

    [Fact]
    public void FR15_UrlPasswordWithEmptyUser_IsRedacted()
    {
        var password = Filler(16);

        AssertRedacted($"redis://:{password}@cache:6379/0", password, RedactionKind.ConnectionString);
    }

    [Fact]
    public void FR15_UrlPasswordContainingASlash_IsRedacted()
    {
        var password = "ab/" + Filler(12);

        AssertRedacted($"postgres://app:{password}@db/main", password, RedactionKind.ConnectionString);
    }

    [Fact]
    public void FR15_QuotedKeyValueConnectionStringPassword_IsRedacted()
    {
        var password = "p w;" + Filler(12);

        AssertRedacted($"Server=db;Uid=app;Pwd='{password}';", password, RedactionKind.ConnectionString);
    }

    [Fact]
    public void FR15_EnvValueOnAnAddedDiffLine_IsRedacted()
    {
        var value = Filler(16);

        AssertRedacted($"@@ -1 +1 @@\n+DB_PASS={value}\n", value, RedactionKind.EnvValue);
    }

    [Fact]
    public void FR15_AwsKeyGluedAfterAnUnderscore_IsRedacted()
    {
        var key = "AKIA" + new string('Q', 16);

        AssertRedacted($"id_{key} end", key, RedactionKind.AwsKey);
    }

    [Theory]
    [InlineData("password = [REDACTED:x]{0}")]
    [InlineData("token = \"[REDACTED:{0}\"")]
    [InlineData("DB_PASS=[REDACTED:{0}")]
    [InlineData("DB_PASS=[REDACTED:x]{0}")]
    [InlineData("postgres://u:[REDACTED:{0}@h/db")]
    [InlineData("Server=db;Password=[REDACTED:x]{0};")]
    public void FR15_ForgedMarker_DoesNotShieldTheSecret(string format)
    {
        var secret = Filler(24);

        var result = redactor.Redact(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, secret)).Value;

        Assert.DoesNotContain(secret, result, StringComparison.Ordinal);
    }

    private void AssertRedacted(string text, string secret, string kind)
    {
        var result = redactor.Redact(text).Value;

        Assert.Equal(text.Replace(secret, $"[REDACTED:{kind}]", StringComparison.Ordinal), result);
    }
}

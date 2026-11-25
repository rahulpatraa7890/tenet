using Tenet.Core.Redaction;
using Tenet.Core.Results;
using static Tenet.Core.Tests.Redaction.FakeSecret;

namespace Tenet.Core.Tests.Redaction;

// SPEC.md §8: one positive and one negative sample per built-in kind. Every fake secret is built at run time from
// pieces, so no realistic secret literal sits in the source (secret scanners and push protection would flag it).
public sealed class RedactorTests
{
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    [Fact]
    public void FR15_AnthropicKey_IsRedacted()
    {
        var key = "sk-ant-" + "api03-" + Filler(90);

        AssertRedacted($"export KEY_IN_TEXT is {key} here", key, RedactionKind.AnthropicKey);
    }

    [Fact]
    public void FR15_AnthropicKeyLookalike_IsKept()
    {
        AssertKept("the prefix sk-ant-api03-abc is too short to be a key");
    }

    [Fact]
    public void FR15_OpenAiKey_IsRedacted()
    {
        var key = "sk-" + "proj-" + Filler(48);

        AssertRedacted($"client = new OpenAI({key})", key, RedactionKind.OpenAiKey);
    }

    [Fact]
    public void FR15_OpenAiKeyLookalike_IsKept()
    {
        AssertKept("run the risk-free task-runner with sk-short");
    }

    [Fact]
    public void FR15_GoogleKey_IsRedacted()
    {
        var key = "AIza" + Filler(35);

        AssertRedacted($"maps key {key} end", key, RedactionKind.GoogleKey);
    }

    [Fact]
    public void FR15_GoogleKeyLookalike_IsKept()
    {
        AssertKept("AIzaShort is not a key");
    }

    [Fact]
    public void FR15_AwsAccessKey_IsRedacted()
    {
        var key = "AKIA" + new string('Q', 16);

        AssertRedacted($"aws id {key} end", key, RedactionKind.AwsKey);
    }

    [Fact]
    public void FR15_AwsAccessKeyLookalike_IsKept()
    {
        AssertKept("AKIA1234 is only a prefix");
    }

    [Fact]
    public void FR15_GitHubToken_IsRedacted()
    {
        var token = "ghp_" + Filler(36);

        AssertRedacted($"git remote uses {token} today", token, RedactionKind.GitHubToken);
    }

    [Fact]
    public void FR15_GitHubTokenLookalike_IsKept()
    {
        AssertKept("ghp_short and github_pat_ are just words");
    }

    [Fact]
    public void FR15_SlackToken_IsRedacted()
    {
        var token = "xoxb-" + "1234567890-" + Filler(24);

        AssertRedacted($"slack {token} end", token, RedactionKind.SlackToken);
    }

    [Fact]
    public void FR15_SlackTokenLookalike_IsKept()
    {
        AssertKept("xoxb- alone and xoxz-1234567890 are not tokens");
    }

    [Fact]
    public void FR15_StripeSecretKey_IsRedacted()
    {
        var key = "sk_" + "live_" + Filler(24);

        AssertRedacted($"stripe {key} end", key, RedactionKind.StripeKey);
    }

    [Fact]
    public void FR15_StripePublishableKey_IsKept()
    {
        // A publishable key is public by design.
        AssertKept("stripe pk_" + "test_" + Filler(24) + " end");
    }

    [Fact]
    public void FR15_BearerToken_IsRedacted_AndTheSchemeIsKept()
    {
        var token = Filler(32);

        var result = redactor.Redact($"Authorization: Bearer {token}").Value;

        Assert.Equal($"Authorization: Bearer [REDACTED:{RedactionKind.BearerToken}]", result);
    }

    [Fact]
    public void FR15_BearerWord_IsKept()
    {
        AssertKept("the bearer of bad news brought a token");
    }

    [Fact]
    public void FR15_Jwt_IsRedacted()
    {
        var jwt = "eyJ" + Filler(20) + ".eyJ" + Filler(30) + "." + Filler(40);

        AssertRedacted($"cookie={jwt};", jwt, RedactionKind.Jwt);
    }

    [Fact]
    public void FR15_JwtLookalike_IsKept()
    {
        AssertKept("eyJhbGciOiJ.eyJzdWIi has only two short parts");
    }

    [Fact]
    public void FR15_PrivateKeyBlock_IsRedacted()
    {
        var block = Dashes("BEGIN RSA " + "PRIVATE KEY") + "\n" + Filler(64) + "\n" + Filler(40) + "\n" +
            Dashes("END RSA " + "PRIVATE KEY");

        AssertRedacted($"key file:\n{block}\nafter", block, RedactionKind.PrivateKey);
    }

    [Fact]
    public void FR15_PrivateKeyBlock_WithoutEnd_IsRedactedToTheEndOfTheText()
    {
        var body = Filler(64);
        var text = "key file:\n" + Dashes("BEGIN " + "PRIVATE KEY") + "\n" + body;

        var result = redactor.Redact(text).Value;

        Assert.DoesNotContain(body, result, StringComparison.Ordinal);
        Assert.Equal($"key file:\n[REDACTED:{RedactionKind.PrivateKey}]", result);
    }

    [Fact]
    public void FR15_PublicKeyBlock_IsKept()
    {
        AssertKept(Dashes("BEGIN PUBLIC KEY") + "\n" + Filler(64) + "\n" + Dashes("END PUBLIC KEY"));
    }

    [Fact]
    public void FR15_UrlConnectionStringPassword_IsRedacted()
    {
        var password = "pw" + Filler(12);

        var result = redactor.Redact($"postgres://app:{password}@db.internal:5432/main").Value;

        Assert.Equal($"postgres://app:[REDACTED:{RedactionKind.ConnectionString}]@db.internal:5432/main", result);
    }

    [Fact]
    public void FR15_KeyValueConnectionStringPassword_IsRedacted()
    {
        var password = "pw" + Filler(12);

        var result = redactor.Redact($"Server=db;Database=main;User Id=app;Password={password};").Value;

        Assert.Equal($"Server=db;Database=main;User Id=app;Password=[REDACTED:{RedactionKind.ConnectionString}];", result);
    }

    [Fact]
    public void FR15_ConnectionStringWithoutPassword_IsKept()
    {
        AssertKept("postgres://app@db.internal:5432/main and Server=db;Database=main;Integrated Security=true;");
    }

    [Fact]
    public void FR15_SecretAssignment_IsRedacted()
    {
        var value = "v" + Filler(10);

        var result = redactor.Redact($"db_password = \"{value}\"").Value;

        Assert.Equal($"db_password = \"[REDACTED:{RedactionKind.Assignment}]\"", result);
    }

    [Fact]
    public void FR15_SecretComparisonAndLookalikeNames_AreKept()
    {
        AssertKept("if (password == expected) { passwordLength = 12; token_count = 3; }");
    }

    [Fact]
    public void FR15_EnvFileValue_IsRedacted()
    {
        // Owner decision (b), 2026-11-25: only keys that name a secret are redacted.
        var value = "db" + Filler(8) + ".internal";

        var result = redactor.Redact($"DB_PASS={value}\nexport GITHUB_TOKEN={value}\nREGION=eu-west-1\n").Value;

        Assert.Equal(
            $"DB_PASS=[REDACTED:{RedactionKind.EnvValue}]\nexport GITHUB_TOKEN=[REDACTED:{RedactionKind.EnvValue}]\nREGION=eu-west-1\n",
            result);
    }

    [Fact]
    public void FR15_CodeConstantAndEmptyEnvValue_AreKept()
    {
        AssertKept("MAX_SIZE = 10\nEMPTY_VALUE=\nlowercase=value\n");
    }

    [Fact]
    public void FR15_AlreadyRedactedValue_IsNotRedactedAgain()
    {
        var token = "ghp_" + Filler(36);

        var result = redactor.Redact($"api_token = {token}").Value;

        Assert.Equal($"api_token = [REDACTED:{RedactionKind.GitHubToken}]", result);
    }

    [Fact]
    public void FR15_ExtraPattern_IsRedacted()
    {
        var extra = Redactor.Create([@"ACME-[0-9]{6}"]).Value;

        var result = extra.Redact("ticket ACME-123456 closed").Value;

        Assert.Equal($"ticket [REDACTED:{RedactionKind.Extra}] closed", result);
    }

    [Fact]
    public void FR15_ExtraPattern_NonMatch_IsKept()
    {
        var extra = Redactor.Create([@"ACME-[0-9]{6}"]).Value;

        const string Text = "ticket ACME-12 closed";
        Assert.Equal(Text, extra.Redact(Text).Value);
    }

    [Fact]
    public void FR15_InvalidExtraPattern_IsAConfigError_ThatDoesNotEchoThePattern()
    {
        const string Pattern = "secret-([a-z";

        var result = Redactor.Create(["ok-[0-9]+", Pattern]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("redaction.extra_patterns[1]", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Pattern, result.Error.Message, StringComparison.Ordinal);
    }

    // The repo config is untrusted (R-SEC-9): extra patterns run on a linear-time engine, so a pattern that needs
    // backtracking (a back-reference) is rejected instead of risking a runaway match inside a hook.
    [Fact]
    public void FR15_ExtraPatternNeedingBacktracking_IsAConfigError()
    {
        var result = Redactor.Create([@"(a)\1"]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }

    [Fact]
    public void FR15_TextWithoutSecrets_IsUnchanged()
    {
        AssertKept("public int Add(int a, int b) => a + b;");
    }

    // A pattern that matches empty text would put a marker between every character.
    [Theory]
    [InlineData("")]
    [InlineData("^")]
    [InlineData("a*")]
    public void FR15_ExtraPatternMatchingEmptyText_IsAConfigError(string pattern)
    {
        var result = Redactor.Create([pattern]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("empty", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR15_ExtraPatternWithOnlyEmptyMatches_RedactsNothing()
    {
        var extra = Redactor.Create([@"\b"]).Value;

        const string Text = "plain words here";
        Assert.Equal(Text, extra.Redact(Text).Value);
    }

    [Fact]
    public void FR15_ExtraPattern_DoesNotRewriteAMarker()
    {
        var extra = Redactor.Create(["REDACTED", "github-token"]).Value;
        var token = "ghp_" + Filler(36);

        var result = extra.Redact($"use {token} now").Value;

        Assert.Equal($"use [REDACTED:{RedactionKind.GitHubToken}] now", result);
    }

    [Fact]
    public void FR15_ExtraPatternTooLargeForTheEngine_IsAConfigError_WithAnAccurateReason()
    {
        var result = Redactor.Create(["(a{1000}){1000}"]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("too large", result.Error.Message, StringComparison.Ordinal);
    }

    private void AssertRedacted(string text, string secret, string kind)
    {
        var result = redactor.Redact(text).Value;

        Assert.DoesNotContain(secret, result, StringComparison.Ordinal);
        Assert.Equal(text.Replace(secret, $"[REDACTED:{kind}]", StringComparison.Ordinal), result);
    }

    private void AssertKept(string text) => Assert.Equal(text, redactor.Redact(text).Value);
}

namespace Tenet.Core.Redaction;

/// <summary>The kind names written into <c>[REDACTED:&lt;kind&gt;]</c> markers (SPEC.md §8), defined once (R-CODE-5).</summary>
public static class RedactionKind
{
    /// <summary>An Anthropic API key.</summary>
    public const string AnthropicKey = "anthropic-key";

    /// <summary>An OpenAI API key.</summary>
    public const string OpenAiKey = "openai-key";

    /// <summary>A Google API key.</summary>
    public const string GoogleKey = "google-key";

    /// <summary>An AWS access key id.</summary>
    public const string AwsKey = "aws-key";

    /// <summary>A GitHub token.</summary>
    public const string GitHubToken = "github-token";

    /// <summary>A Slack token.</summary>
    public const string SlackToken = "slack-token";

    /// <summary>A Stripe secret or restricted key.</summary>
    public const string StripeKey = "stripe-key";

    /// <summary>The token of an HTTP bearer credential.</summary>
    public const string BearerToken = "bearer-token";

    /// <summary>The credential in an <c>Authorization</c> or API-key HTTP header.</summary>
    public const string AuthHeader = "auth-header";

    /// <summary>A JSON Web Token.</summary>
    public const string Jwt = "jwt";

    /// <summary>A PEM private key block.</summary>
    public const string PrivateKey = "private-key";

    /// <summary>The password in a connection string.</summary>
    public const string ConnectionString = "connection-string";

    /// <summary>The value of a <c>password</c>, <c>secret</c>, <c>token</c> or <c>api_key</c> assignment.</summary>
    public const string Assignment = "assignment";

    /// <summary>A value in a <c>.env</c>-style <c>KEY=value</c> line.</summary>
    public const string EnvValue = "env-value";

    /// <summary>A match of a pattern from <c>redaction.extra_patterns</c>.</summary>
    public const string Extra = "extra";
}

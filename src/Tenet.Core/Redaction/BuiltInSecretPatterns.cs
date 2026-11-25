using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Tenet.Core.Redaction;

/// <summary>
/// The built-in secret kinds of SPEC.md §8, as gitleaks-style source-generated regexes (R-AOT-2). Order matters: the
/// specific kinds run first, so a provider key inside an assignment is labelled with its provider, and the generic
/// kinds skip a value that is exactly one <c>[REDACTED:&lt;kind&gt;]</c> marker.
/// </summary>
/// <remarks>
/// Redaction runs in hooks on text an attacker can shape, so every pattern must stay linear (R-PERF-1). Each one starts
/// only where its token can begin (a lookbehind instead of <c>\b</c>, so a run is never rescanned from inside), scans
/// with atomic groups, and bounds any run that could otherwise be rescanned from many starts.
/// </remarks>
internal static partial class BuiltInSecretPatterns
{
    private const string Marker = RedactionMarker.Pattern;

    private const string HeaderValue =
        @"(?<secret>(?!" + Marker + @"(?![^\s""',;]))(?>[^\s""',;]{8,}))";

    // After a ';' the password runs, spaces included, to the next ';' or the end of the line: every start sits behind
    // its own ';', so no character is scanned from two starts.
    private const string KeyValuePasswordAfterSemicolon =
        @"(?:" + AssignmentSecretPatterns.Quoted +
        @"|(?<secret>(?!" + Marker + @"[ \t]*(?:;|[\r\n]|\z))(?>[^;""'\s]+(?:[ \t]+[^;""'\s]+)*)))";

    // Without a ';' before it, '=' also ends the password (trailing '=' padding is added back), so a run of
    // "password=password=..." never makes every start rescan the rest of the line.
    private const string KeyValuePasswordBeforeSemicolon =
        @"(?:" + AssignmentSecretPatterns.Quoted +
        @"|(?<secret>(?!" + Marker + @"(?![^;""'\s=,()]))(?>[^;""'\s=,()]+(?:[ \t]+[^;""'\s=,()]+)*)=*))";

    /// <summary>All built-in kinds, in the order they are applied.</summary>
    public static ImmutableArray<SecretPattern> All { get; } =
    [
        new(RedactionKind.PrivateKey, PrivateKey()),
        new(RedactionKind.Jwt, Jwt()),
        new(RedactionKind.AnthropicKey, AnthropicKey()),
        new(RedactionKind.OpenAiKey, OpenAiKey()),
        new(RedactionKind.GoogleKey, GoogleKey()),
        new(RedactionKind.AwsKey, AwsKey()),
        new(RedactionKind.GitHubToken, GitHubToken()),
        new(RedactionKind.SlackToken, SlackToken()),
        new(RedactionKind.StripeKey, StripeKey()),
        new(RedactionKind.BearerToken, BearerToken()),
        new(RedactionKind.AuthHeader, AuthorizationHeader()),
        new(RedactionKind.AuthHeader, ApiKeyHeader()),
        new(RedactionKind.ConnectionString, ConnectionStringUrl()),
        new(RedactionKind.ConnectionString, ConnectionStringKeyValue()),
        .. AssignmentSecretPatterns.All,
    ];

    // PEM and PGP blocks. A block cut off before its END line (a truncated transcript) is redacted to the end.
    [GeneratedRegex(
        @"-----BEGIN[ A-Z0-9]*PRIVATE KEY(?: BLOCK)?-----[\s\S]*?(?:-----END[ A-Z0-9]*PRIVATE KEY(?: BLOCK)?-----|\z)")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])eyJ(?>[A-Za-z0-9_-]{10,})\.eyJ(?>[A-Za-z0-9_-]{10,})\.(?>[A-Za-z0-9_-]{10,})")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])sk-ant-(?>[a-z0-9]+)-(?>[A-Za-z0-9_-]{32,})")]
    private static partial Regex AnthropicKey();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])sk-(?:proj-|svcacct-|admin-)?(?>[A-Za-z0-9_-]{32,})")]
    private static partial Regex OpenAiKey();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])AIza[0-9A-Za-z_-]{35}")]
    private static partial Regex GoogleKey();

    // '_' may come before the key (id_AKIA...): only a letter or digit there means it is part of a longer word.
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:AKIA|ASIA|ABIA|ACCA)[A-Z0-9]{16}(?![A-Za-z0-9])")]
    private static partial Regex AwsKey();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:gh[pousr]_(?>[A-Za-z0-9]{36,})|github_pat_(?>[A-Za-z0-9_]{22,}))")]
    private static partial Regex GitHubToken();

    // Bot, user and app tokens, and the secret path of an incoming-webhook URL.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9-])(?:xox[abposr]|xapp-[0-9])-(?>[0-9A-Za-z-]{10,})" +
        @"|hooks\.slack\.com/services/(?<secret>T(?>[A-Za-z0-9_]+)/B(?>[A-Za-z0-9_]+)/(?>[A-Za-z0-9_]+))")]
    private static partial Regex SlackToken();

    // Secret, restricted and webhook-signing keys. Publishable keys (pk_) are public by design and are kept.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_])(?:(?:sk|rk)_(?:live|test)_(?>[0-9A-Za-z]{16,})|whsec_(?>[0-9A-Za-z]{24,}))")]
    private static partial Regex StripeKey();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])bearer[ \t]+(?<secret>(?>[A-Za-z0-9._~+/-]{16,})=*)", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    // Authorization: <scheme> <credential>, for any scheme (Basic, token, a short Bearer token).
    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])authorization[ \t]*:[ \t]*(?:(?>[A-Za-z]+)[ \t]+)?" + HeaderValue,
        RegexOptions.IgnoreCase)]
    private static partial Regex AuthorizationHeader();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])(?:x-api-key|api-key|x-auth-token|x-access-token)[ \t]*:[ \t]*" + HeaderValue,
        RegexOptions.IgnoreCase)]
    private static partial Regex ApiKeyHeader();

    // scheme://user:password@host. The user may be empty (redis://:pw@host); the password may hold '/' and ':'.
    // A ${VAR} placeholder is not a password.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9+.-])(?>[A-Za-z][A-Za-z0-9+.-]*)://(?>[^\s:/@]*):" +
        @"(?<secret>(?!" + Marker + @"@)(?!\$\{)(?>[^\s@]{1,128}))@")]
    private static partial Regex ConnectionStringUrl();

    // Key=value;... form: Password or Pwd after a ';', or written as password=value right before a ';'. Code such as
    // `const password = req.body.password;` has neither shape.
    [GeneratedRegex(
        @"(?<=;[ \t]{0,16})(?:password|pwd)[ \t]*=[ \t]*" + KeyValuePasswordAfterSemicolon +
        @"|(?<![\w.$-])(?:password|pwd)=" + KeyValuePasswordBeforeSemicolon + @"(?=[ \t]*;)",
        RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionStringKeyValue();
}

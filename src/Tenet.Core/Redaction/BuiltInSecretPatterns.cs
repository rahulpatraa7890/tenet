using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Tenet.Core.Redaction;

/// <summary>
/// The built-in secret kinds of SPEC.md §8, as gitleaks-style source-generated regexes (R-AOT-2). Order matters: the
/// specific kinds run first, so a provider key inside an assignment is labelled with its provider, and the generic
/// kinds skip values that are already a <c>[REDACTED:</c> marker.
/// </summary>
internal static partial class BuiltInSecretPatterns
{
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
        new(RedactionKind.ConnectionString, ConnectionStringUrl()),
        new(RedactionKind.ConnectionString, ConnectionStringKeyValue()),
        new(RedactionKind.Assignment, Assignment()),
        new(RedactionKind.EnvValue, EnvValue()),
    ];

    // A block cut off before its END line (a truncated transcript) is redacted to the end of the text.
    [GeneratedRegex(@"-----BEGIN[ A-Z0-9]*PRIVATE KEY-----[\s\S]*?(?:-----END[ A-Z0-9]*PRIVATE KEY-----|\z)")]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\bsk-ant-[a-z0-9]+-[A-Za-z0-9_-]{32,}")]
    private static partial Regex AnthropicKey();

    [GeneratedRegex(@"\bsk-(?:proj-|svcacct-|admin-)?[A-Za-z0-9_-]{32,}")]
    private static partial Regex OpenAiKey();

    [GeneratedRegex(@"\bAIza[0-9A-Za-z_-]{35}")]
    private static partial Regex GoogleKey();

    [GeneratedRegex(@"\b(?:AKIA|ASIA|ABIA|ACCA)[A-Z0-9]{16}\b")]
    private static partial Regex AwsKey();

    [GeneratedRegex(@"\b(?:gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{22,})")]
    private static partial Regex GitHubToken();

    [GeneratedRegex(@"\bxox[abposr]-[0-9A-Za-z-]{10,}")]
    private static partial Regex SlackToken();

    // Publishable keys (pk_) are public by design and are kept.
    [GeneratedRegex(@"\b(?:sk|rk)_(?:live|test)_[0-9A-Za-z]{16,}")]
    private static partial Regex StripeKey();

    [GeneratedRegex(@"\bbearer[ \t]+(?<secret>[A-Za-z0-9._~+/-]{16,}=*)", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    // scheme://user:password@host
    [GeneratedRegex(@"\b[A-Za-z][A-Za-z0-9+.-]*://[^\s:/@]+:(?<secret>(?!\[REDACTED:)[^\s@/]+)@")]
    private static partial Regex ConnectionStringUrl();

    // Key=value;... form: a Password or Pwd entry that follows or precedes a ';'.
    [GeneratedRegex(
        @"(?:(?<=;[ \t]*)(?:password|pwd)[ \t]*=[ \t]*(?<secret>(?!\[REDACTED:)[^;""'\r\n]*[^;""'\s])|\b(?:password|pwd)[ \t]*=[ \t]*(?<secret>(?!\[REDACTED:)[^;""'\s]+)(?=[ \t]*;))",
        RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionStringKeyValue();

    // password|secret|token|api_key = <value>; '==' and '=>' are comparisons and lambdas, not assignments.
    [GeneratedRegex(
        @"\b[A-Za-z0-9_]*(?:password|passwd|secret|token|api[_-]?key)\b[ \t]*=(?![=>])[ \t]*(?:""(?<secret>(?!\[REDACTED:)[^""\r\n]+)""|'(?<secret>(?!\[REDACTED:)[^'\r\n]+)'|(?<secret>(?!\[REDACTED:)[^\s""';,)]+))",
        RegexOptions.IgnoreCase)]
    private static partial Regex Assignment();

    // A .env-style line: an upper-case KEY, '=' with no spaces around it, and a non-empty value.
    [GeneratedRegex(@"^[ \t]*(?:export[ \t]+)?[A-Z_][A-Z0-9_]*=(?<secret>(?!\[REDACTED:)[^\r\n]+)", RegexOptions.Multiline)]
    private static partial Regex EnvValue();
}

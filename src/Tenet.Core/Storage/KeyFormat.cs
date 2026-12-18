using System.Text.RegularExpressions;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Checks the keys, hashes and the transcript path that stores take as plain strings (SPEC.md §6). They are not
/// redacted, so they must have their expected form: a refused value is never echoed in the error, since it might be a
/// secret (R-ERR-5).
/// </summary>
public static partial class KeyFormat
{
    /// <summary>A session id: 8 to 64 lowercase hex digits and dashes, starting with a hex digit (a lowercase UUID).</summary>
    public static Error? CheckSessionId(string value) =>
        Check(SessionIdPattern().IsMatch(value), "session id", "8 to 64 lowercase hex digits and dashes");

    /// <summary>A git object id, patch id or content hash: exactly 40 or 64 lowercase hex digits. Null is allowed.</summary>
    public static Error? CheckHexDigest(string? value, string name) =>
        value is null ? null : Check(HexDigestPattern().IsMatch(value), name, "40 or 64 lowercase hex digits");

    /// <summary>A transcript path: fully qualified on this OS, since <c>tenet sync</c> reopens it. Null is allowed.</summary>
    public static Error? CheckTranscriptPath(string? value) =>
        value is null ? null : Check(Path.IsPathFullyQualified(value), "transcript path", "a fully qualified path");

    /// <summary>An LLM call id (SPEC.md §9): 1 to 32 letters, digits, dashes or underscores, such as <c>C1</c>.</summary>
    public static Error? CheckCallId(string value) =>
        Check(CallIdPattern().IsMatch(value), "LLM call id", "1 to 32 letters, digits, dashes or underscores");

    /// <summary>A SHA-256 digest (prompt version, input hash; SPEC.md §9.1): exactly 64 lowercase hex digits.</summary>
    public static Error? CheckSha256(string value, string name) =>
        Check(Sha256Pattern().IsMatch(value), name, "64 lowercase hex digits");

    /// <summary>A model name from the user config: 1 to 200 characters, none of them a control character.</summary>
    public static Error? CheckModelName(string value) =>
        Check(value.Length is > 0 and <= 200 && !value.Any(char.IsControl), "model name", "1 to 200 characters, no control characters");

    /// <summary>A lease name (SPEC.md §9): 1 to 32 lowercase letters, such as <c>learn</c>.</summary>
    public static Error? CheckLeaseName(string value) =>
        Check(LeaseNamePattern().IsMatch(value), "lease name", "1 to 32 lowercase letters");

    /// <summary>A lease holder (DECISIONS P2-32 (f)): a GUID as 32 lowercase hex digits.</summary>
    public static Error? CheckLeaseHolder(string value) =>
        Check(LeaseHolderPattern().IsMatch(value), "lease holder", "32 lowercase hex digits");

    /// <summary>
    /// A rule id, pack name or source rule id (SPEC.md §5.3, §5.8; DECISIONS P3-4 g): a slug as <see cref="RuleId"/>.
    /// Null is allowed.
    /// </summary>
    public static Error? CheckSlug(string? value, string name) =>
        value is null ? null : Check(RuleId.IsValid(value), name, "a slug of at most 64 lowercase letters, digits and dashes, not only digits");

    /// <summary>A rule's language (SPEC.md §5.3): one of the canonical names of the pinned ast-grep's built-in languages.</summary>
    public static Error? CheckLanguage(string value) =>
        Check(AstGrepLanguages.Names.Contains(value, StringComparer.Ordinal), "language", "a canonical ast-grep language name");

    [GeneratedRegex(@"\A[a-z]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LeaseNamePattern();

    [GeneratedRegex(@"\A[0-9a-f]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LeaseHolderPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CallIdPattern();

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Pattern();

    // \z, not $: $ also matches before a final newline.
    [GeneratedRegex(@"\A[0-9a-f][0-9a-f-]{7,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SessionIdPattern();

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexDigestPattern();

    private static Error? Check(bool valid, string name, string expected) => valid
        ? null
        : new Error(ErrorCode.KeyFormatInvalid, $"The {name} is not in its expected form ({expected}). Nothing was stored.");
}

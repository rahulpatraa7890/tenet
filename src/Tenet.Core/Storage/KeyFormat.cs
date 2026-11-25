using System.Text.RegularExpressions;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Checks the keys and hashes that stores take as plain strings (SPEC.md §6). They are not redacted, so they must look
/// like keys: a refused value is never echoed in the error, since it might be a secret (R-ERR-5).
/// </summary>
internal static partial class KeyFormat
{
    /// <summary>A session id: a UUID or similar id of 8 to 64 hex digits and dashes, starting with a digit.</summary>
    public static Error? CheckSessionId(string value) =>
        Check(SessionIdPattern(), value, "session id", "a UUID-like id of 8 to 64 hex digits and dashes");

    /// <summary>A git object id, patch id or content hash: SHA-1 or SHA-256 in lowercase hex. Null is allowed.</summary>
    public static Error? CheckHexDigest(string? value, string name) =>
        value is null ? null : Check(HexDigestPattern(), value, name, "40 or 64 lowercase hex digits");

    // \z, not $: $ also matches before a final newline.
    [GeneratedRegex(@"\A[0-9A-Fa-f][0-9A-Fa-f-]{7,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SessionIdPattern();

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexDigestPattern();

    private static Error? Check(Regex pattern, string value, string name, string expected)
    {
        ArgumentNullException.ThrowIfNull(value);

        return pattern.IsMatch(value)
            ? null
            : new Error(ErrorCode.KeyFormatInvalid, $"The {name} is not a valid key; expected {expected}. Nothing was stored.");
    }
}

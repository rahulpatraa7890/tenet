using System.Text.RegularExpressions;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Checks the keys, hashes and the transcript path that stores take as plain strings (SPEC.md §6). They are not
/// redacted, so they must have their expected form: a refused value is never echoed in the error, since it might be a
/// secret (R-ERR-5).
/// </summary>
internal static partial class KeyFormat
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

    // \z, not $: $ also matches before a final newline.
    [GeneratedRegex(@"\A[0-9a-f][0-9a-f-]{7,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SessionIdPattern();

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexDigestPattern();

    private static Error? Check(bool valid, string name, string expected) => valid
        ? null
        : new Error(ErrorCode.KeyFormatInvalid, $"The {name} is not in its expected form ({expected}). Nothing was stored.");
}

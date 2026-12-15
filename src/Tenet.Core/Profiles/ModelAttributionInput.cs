using Tenet.Core.Redaction;

namespace Tenet.Core.Profiles;

/// <summary>
/// One hit to attribute (SPEC.md §7.9): its repo-relative <paramref name="File"/> as the violation stores it, the text
/// of its <paramref name="Line"/> (both redacted, R-SEC-1; the line as its content hash reads it, SPEC.md §7.8
/// Details), and the session's current model as stored on the session (<paramref name="SessionModel"/>; null outside
/// a session).
/// </summary>
public sealed record ModelAttributionInput(Redacted<string> File, Redacted<string> Line, string? SessionModel);

using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Checks;

/// <summary>A hit dropped by a <c>tenet-ignore</c> comment, with the comment's reason, redacted (SPEC.md §7.8 step 3; R-SEC-1).</summary>
public sealed record SuppressedHit(Hit Hit, Redacted<string> Reason);

using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Checks.Runs;

/// <summary>
/// An engine hit with the rest of its violation key (SPEC.md §7.8 step 6; DECISIONS T4.3-1): the hash of its line and its
/// occurrence, the 0-based index of that hash among the rule's hits in the file, in line order; and the line as the hash
/// reads it (trailing whitespace trimmed, redacted; empty when the file could not be read), for attribution (SPEC.md §7.9).
/// </summary>
internal sealed record KeyedHit(Hit Hit, string ContentHash, int Occurrence, Redacted<string> Line);

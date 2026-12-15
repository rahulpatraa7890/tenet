using Tenet.Core.Domain;

namespace Tenet.Checks.Runs;

/// <summary>
/// An engine hit with the rest of its violation key (SPEC.md §7.8 step 6; DECISIONS T4.3-1): the hash of its line and its
/// occurrence, the 0-based index of that hash among the rule's hits in the file, in line order.
/// </summary>
internal sealed record KeyedHit(Hit Hit, string ContentHash, int Occurrence);

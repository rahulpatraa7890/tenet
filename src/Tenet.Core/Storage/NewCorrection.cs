using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>
/// A correction to store. Its source, session and commit come from <see cref="Evidence"/>, so they always agree with
/// its <c>evidence_ref</c>. Free text is redacted (R-SEC-1). <c>After</c> is null only for a chat correction with no
/// later AI edit to the region (SPEC.md §7.3); <c>RuleStatement</c> is C1's statement for a chat correction and null
/// for a silent one until it joins a cluster (§7.4).
/// </summary>
public sealed record NewCorrection(
    EvidenceRef Evidence,
    Redacted<string> Model,
    Redacted<string> File,
    Redacted<string> Language,
    DateTimeOffset Timestamp,
    Redacted<string> Before,
    Redacted<string>? After,
    Redacted<string>? RuleStatement);

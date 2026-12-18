using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// Records violations and moves them through their lifecycle (R-PAT-4, R-PAT-8; SPEC.md §7.8; ARCHITECTURE.md §5;
/// DECISIONS W4-d). Each write is one short <c>BEGIN IMMEDIATE</c> transaction (R-PERF-5). Every member also fails with
/// DatabaseBusy.
/// </summary>
public interface IViolationStore
{
    /// <summary>
    /// Records <paramref name="violations"/> in one transaction and returns the stored violation of each, in the same
    /// order. A violation already stored with the same rule, file, session (or none), source, content hash and occurrence
    /// is not stored again: its stored row is kept, only its line is moved to the given line, and it is returned
    /// (SPEC.md §7.8 step 6; DECISIONS T4.3-1). A returned row may therefore have
    /// any status and mode, not the ones asked for: for example an existing open row when suppressed was asked, or a fixed
    /// row when the same hit came back. The caller compares each returned row with what it asked for; this store does
    /// not reopen or change a row it finds. A fixed violation whose hit came back moves back to open (owner decision
    /// 2026-12-14): the caller does that with <see cref="TransitionAsync"/>. Fails, storing nothing, with
    /// KeyFormatInvalid when a rule id, session id or content hash is not in its form (the value is never echoed), and with
    /// TransitionNotAllowed when a violation would start in a status other than open or suppressed.
    /// </summary>
    Task<Result<IReadOnlyList<Violation>>> RecordAsync(IReadOnlyList<NewViolation> violations, CancellationToken cancellationToken);

    /// <summary>Returns the violation with <paramref name="id"/>, or null when none is stored.</summary>
    Task<Result<Violation?>> GetAsync(long id, CancellationToken cancellationToken);

    /// <summary>
    /// The open violations of <paramref name="file"/> recorded by <paramref name="source"/> in session
    /// <paramref name="sessionId"/> (or, when it is null, outside any session), by id: the ones a later check of that
    /// file can mark fixed (SPEC.md §7.8 step 7). Fails with KeyFormatInvalid when the session id is not in its form.
    /// </summary>
    Task<Result<IReadOnlyList<Violation>>> ListOpenAsync(
        Redacted<string> file, ViolationSource source, string? sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// The violations of <paramref name="file"/> marked <c>wrong</c> or <c>not_wanted</c>, in any session and source, by id: a
    /// later hit of the same rule and content hash in that file is neither reported nor recorded again (SPEC.md §7.8;
    /// DECISIONS W4-d T4.3 (3)).
    /// </summary>
    Task<Result<IReadOnlyList<Violation>>> ListMarkedAsync(Redacted<string> file, CancellationToken cancellationToken);

    /// <summary>
    /// Moves every violation in <paramref name="ids"/> to <paramref name="to"/> through <see cref="ViolationLifecycle"/>, in
    /// one transaction, keeping <paramref name="reason"/>, which a move to suppressed or bypassed needs and no other move
    /// takes; a move back to open clears the stored reason (DECISIONS T4.3-8). False, changing nothing, when an id is not
    /// stored. Fails with TransitionNotAllowed, changing nothing, when the lifecycle refuses the move of any of them.
    /// The ids are checked in list order and the first problem is the one reported, so a batch with both an unknown id and
    /// a refused move reports whichever comes first. An empty list is true and opens no transaction.
    /// </summary>
    Task<Result<bool>> TransitionAsync(
        IReadOnlyList<long> ids, ViolationStatus to, Redacted<string>? reason, CancellationToken cancellationToken);
}

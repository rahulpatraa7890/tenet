using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The <c>rules</c> table: an index of the rule files, rebuilt from the files (ARCHITECTURE.md §5; SPEC.md §6;
/// Repository, R-PAT-4). Callers rebuild it after every successful full load; only rules that loaded are indexed.
/// </summary>
public interface IRuleIndex
{
    /// <summary>Replaces every row with <paramref name="rules"/> in one short transaction; nothing changes on a failure.</summary>
    Task<Result> ReplaceAllAsync(IReadOnlyList<NewRuleIndexEntry> rules, CancellationToken cancellationToken);

    /// <summary>Every indexed rule, by id.</summary>
    Task<Result<IReadOnlyList<Rule>>> ListAsync(CancellationToken cancellationToken);
}

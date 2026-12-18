using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.Runs;

/// <summary>
/// The hits a developer marked as a false alarm (<c>tenet wrong</c>, SPEC.md §7.12): the (rule, file, content hash) of
/// every <c>wrong</c> or <c>not_wanted</c> mark in the files that have hits. Such a hit is hidden outside CI (DECISIONS
/// W4-d T4.3 (3)) and is not fixed by <c>tenet fix</c>. Shared by the check run and <c>tenet fix</c>.
/// </summary>
internal sealed class MarkedHits(IViolationStore violations, IRedactor redactor)
{
    /// <summary>The marks of the files of <paramref name="keyed"/>; a failure to read them is the result's failure.</summary>
    public async Task<Result<HashSet<(string RuleId, string File, string ContentHash)>>> FindAsync(
        IReadOnlyList<KeyedHit> keyed, CancellationToken cancellationToken)
    {
        var marks = new HashSet<(string, string, string)>();
        foreach (var file in keyed.Select(key => key.Hit.File).Distinct(StringComparer.Ordinal))
        {
            var listed = await violations.ListMarkedAsync(redactor.Redact(file), cancellationToken).ConfigureAwait(false);
            if (!listed.IsSuccess)
            {
                return Result<HashSet<(string, string, string)>>.Failure(listed.Error);
            }

            marks.UnionWith(listed.Value.Select(mark => (mark.RuleId, file, mark.ContentHash)));
        }

        return Result<HashSet<(string, string, string)>>.Success(marks);
    }
}

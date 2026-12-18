using Tenet.Checks.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Repository;

namespace Tenet.Checks.Runs;

/// <summary>
/// Finds the <c>tenet-ignore</c> comments whose rule no longer matches the next line (SPEC.md §7.8 step 8; DECISIONS W4-d
/// T4.3 (4), W4-f T4.3-4). It reads the given files, each once with the 1 MiB limit; a comment is unused when the engine
/// found no hit of its rule on the next line. A comment naming a rule in <c>off</c> mode is not reported; one naming a rule
/// that did not load is. A file that cannot be read gives a notice.
/// </summary>
internal sealed class UnusedSuppressionFinder(IGuardedFiles files)
{
    /// <summary>The unused suppressions of <paramref name="scanned"/>, by file and line, and a notice per unreadable file.</summary>
    public (IReadOnlyList<UnusedSuppression> Unused, IReadOnlyList<HitFilterNotice> Notices) Find(
        string repositoryRoot, IReadOnlyList<string> scanned, IReadOnlyList<RuleFile> rules, IReadOnlyList<Hit> hits)
    {
        var offRules = rules.Where(rule => rule.Mode == RuleMode.Off).Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal);
        var hitAt = hits.Select(hit => (hit.RuleId, hit.File, hit.Line)).ToHashSet();
        var unused = new List<UnusedSuppression>();
        var notices = new List<HitFilterNotice>();
        foreach (var file in scanned)
        {
            if (CheckedFileLines.Read(files, repositoryRoot, file) is not { } lines)
            {
                notices.Add(new HitFilterNotice(file, 0, $"could not read {file} to look for unused tenet-ignore comments"));
                continue;
            }

            for (var i = 0; i < lines.Length; i++)
            {
                if (SuppressionComment.TryRead(lines[i], out var ruleId, out _)
                    && !offRules.Contains(ruleId)
                    && !hitAt.Contains((ruleId, file, i + 2)))
                {
                    unused.Add(new UnusedSuppression(file, i + 1, ruleId));
                }
            }
        }

        return (unused, notices);
    }
}

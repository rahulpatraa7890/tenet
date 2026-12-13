using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;

namespace Tenet.Checks.HitFilters;

/// <summary>
/// Drops a hit on line N when line N−1 is a <c>tenet-ignore</c> comment for the hit's rule with a reason, and keeps the
/// redacted reason, at most 500 characters (SPEC.md §7.8 step 3; DECISIONS W4-b, W4-c; R-SEC-1). A comment without a
/// reason is not honoured: the hit stays and a notice says so. Each file is read once from the working tree through
/// <see cref="IGuardedFiles"/>, at most 1 MiB (R-SEC-16); a file that is missing, too large or unreadable keeps all its
/// hits, with a warning.
/// </summary>
public sealed class SuppressionFilter(IGuardedFiles files, IRedactor redactor) : IHitFilter
{
    /// <summary>The largest file read for suppressions: 1 MiB.</summary>
    public const int MaxFileBytes = 1024 * 1024;

    /// <summary>The longest reason kept, in UTF-16 code units, after redaction (DECISIONS W4-c).</summary>
    public const int MaxReasonLength = 500;

    /// <inheritdoc/>
    public HitFilterOutcome Filter(IReadOnlyList<Hit> hits, HitFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(context);

        var kept = new List<Hit>();
        var suppressed = new List<SuppressedHit>();
        var notices = new List<HitFilterNotice>();
        var noticed = new HashSet<HitFilterNotice>();
        var linesByFile = new Dictionary<string, string[]?>(StringComparer.Ordinal);
        foreach (var hit in hits)
        {
            if (!linesByFile.TryGetValue(hit.File, out var lines))
            {
                lines = ReadLines(context.RepositoryRoot, hit.File);
                linesByFile.Add(hit.File, lines);
                if (lines is null)
                {
                    notices.Add(new HitFilterNotice(
                        hit.File, 0, $"could not read {hit.File} to look for tenet-ignore comments; nothing in it is suppressed"));
                }
            }

            if (LineAbove(lines, hit.Line) is { } above
                && SuppressionComment.TryRead(above, out var ruleId, out var reason)
                && string.Equals(ruleId, hit.RuleId, StringComparison.Ordinal))
            {
                if (reason.Length > 0)
                {
                    suppressed.Add(new SuppressedHit(hit, Capped(redactor.Redact(reason))));
                    continue;
                }

                var notice = new HitFilterNotice(hit.File, hit.Line, $"suppression for {ruleId} has no reason; not honoured");
                if (noticed.Add(notice))
                {
                    notices.Add(notice);
                }
            }

            kept.Add(hit);
        }

        return new HitFilterOutcome(kept, suppressed, notices);
    }

    // A redacted reason over MaxReasonLength cut to its first MaxReasonLength UTF-16 code units, one fewer when that would
    // split a surrogate pair (DECISIONS W4-c). The cut text was already redacted; it goes through the redactor again only
    // because the redactor alone makes a Redacted value (R-SEC-1).
    private Redacted<string> Capped(Redacted<string> reason)
    {
        if (reason.Value.Length <= MaxReasonLength)
        {
            return reason;
        }

        var length = char.IsHighSurrogate(reason.Value[MaxReasonLength - 1]) ? MaxReasonLength - 1 : MaxReasonLength;
        return redactor.Redact(reason.Value[..length]);
    }

    private static string? LineAbove(string[]? lines, int line) =>
        lines is not null && line >= 2 && line - 2 < lines.Length ? lines[line - 2] : null;

    // The file's lines without their line ends, or null when it cannot be read.
    private string[]? ReadLines(string repositoryRoot, string file)
    {
        var path = Path.Combine(repositoryRoot, file.Replace('/', Path.DirectorySeparatorChar));
        var text = files.ReadText(repositoryRoot, path, MaxFileBytes);
        if (!text.IsSuccess || text.Value is null)
        {
            return null;
        }

        var body = text.Value.StartsWith('\uFEFF') ? text.Value[1..] : text.Value;
        return [.. body.Split('\n').Select(line => line.TrimEnd('\r'))];
    }
}

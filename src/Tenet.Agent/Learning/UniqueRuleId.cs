using System.Globalization;
using Tenet.Core.Checks;

namespace Tenet.Agent.Learning;

/// <summary>
/// Makes a generated rule id unique (SPEC.md §9 "Rule generation in learn"; DECISIONS P3-7 (c)): an id already in use
/// gets the first free suffix <c>-2</c>, <c>-3</c>, …, its base cut, together with a dash it then ends with, so the id
/// stays within <see cref="RuleId.MaxLength"/> characters. The LLM is not asked again.
/// </summary>
public static class UniqueRuleId
{
    /// <summary>
    /// <paramref name="id"/> (a valid rule id) when <paramref name="taken"/> does not hold it, else the first free
    /// suffixed form.
    /// </summary>
    public static string Choose(string id, IReadOnlySet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(taken);
        if (!taken.Contains(id))
        {
            return id;
        }

        // At most taken.Count suffixes can be in use, so one of the first taken.Count + 1 is free.
        for (var n = 2; ; n++)
        {
            var suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
            var stem = id.Length + suffix.Length <= RuleId.MaxLength ? id : id[..(RuleId.MaxLength - suffix.Length)].TrimEnd('-');
            var candidate = stem + suffix;
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }
}

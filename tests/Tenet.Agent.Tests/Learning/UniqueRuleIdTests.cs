using Tenet.Agent.Learning;
using Tenet.Core.Checks;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §9 "Rule generation in learn", DECISIONS P3-7 (c): a generated rule id already in use is made unique by Tenet
// with -2, -3, … within 64 characters.
public sealed class UniqueRuleIdTests
{
    [Fact]
    public void FR07_AnIdNotInUse_IsKept()
    {
        Assert.Equal("use-const", UniqueRuleId.Choose("use-const", new HashSet<string>(StringComparer.Ordinal) { "other" }));
    }

    [Fact]
    public void FR07_AnIdInUse_GetsTheFirstFreeSuffix()
    {
        var taken = new HashSet<string>(StringComparer.Ordinal) { "use-const", "use-const-2", "use-const-4" };

        Assert.Equal("use-const-3", UniqueRuleId.Choose("use-const", taken));
    }

    [Fact]
    public void FR07_ALongId_IsCutSoTheSuffixFitsIn64Characters()
    {
        var id = new string('a', 64);

        var chosen = UniqueRuleId.Choose(id, new HashSet<string>(StringComparer.Ordinal) { id });

        Assert.Equal(new string('a', 62) + "-2", chosen);
        Assert.True(RuleId.IsValid(chosen));
    }

    // A cut that ends on a dash drops it, so the id stays a slug.
    [Fact]
    public void FR07_ACutEndingOnADash_DropsTheDash()
    {
        var id = new string('a', 61) + "-bb";

        var chosen = UniqueRuleId.Choose(id, new HashSet<string>(StringComparer.Ordinal) { id });

        Assert.Equal(new string('a', 61) + "-2", chosen);
        Assert.True(RuleId.IsValid(chosen));
    }

    [Fact]
    public void FR07_ManyIdsInUse_StillGiveAValidFreeId()
    {
        var id = new string('b', 64);
        var taken = new HashSet<string>(StringComparer.Ordinal) { id };
        for (var n = 2; n <= 120; n++)
        {
            var suffix = "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            taken.Add(new string('b', 64 - suffix.Length) + suffix);
        }

        var chosen = UniqueRuleId.Choose(id, taken);

        Assert.Equal(new string('b', 60) + "-121", chosen);
        Assert.True(RuleId.IsValid(chosen));
    }
}

using Tenet.Core.Domain;
using Tenet.Hooks.Checks;

namespace Tenet.Hooks.Tests.Checks;

/// <summary>The rules one hook call's check touched, with the modes their rule files set (SPEC.md §7.12).</summary>
public sealed class TouchedRulesTests
{
    [Fact]
    public void FR17_NothingRecorded_IsEmpty() => Assert.Empty(new TouchedRules().FileModes);

    [Fact]
    public void FR17_OnlyTheCheckedRules_AreKept_WithTheirFileModes()
    {
        var touched = new TouchedRules();

        touched.Record([FakeRuleFiles.Rule("no-db", RuleMode.Block), FakeRuleFiles.Rule("no-log", RuleMode.Warn)], ["no-log"]);

        Assert.Equal(new Dictionary<string, RuleMode>(StringComparer.Ordinal) { ["no-log"] = RuleMode.Warn }, touched.FileModes);
    }

    // Pre-commit reads the touched rules at once, with no instance to hold them (review F5).
    [Fact]
    public void FR17_FileModesOf_KeepsOnlyTheCheckedRules() =>
        Assert.Equal(
            new Dictionary<string, RuleMode>(StringComparer.Ordinal) { ["no-db"] = RuleMode.Block },
            TouchedRules.FileModesOf([FakeRuleFiles.Rule("no-db", RuleMode.Block), FakeRuleFiles.Rule("no-log", RuleMode.Warn)], ["no-db"]));
}

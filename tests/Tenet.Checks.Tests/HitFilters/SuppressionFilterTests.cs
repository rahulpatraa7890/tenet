using Tenet.Checks.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Checks.Tests.HitFilters;

// SPEC.md §7.8 step 3 (DECISIONS W4-b): a `tenet-ignore: <rule-id> <reason>` comment on the line above a hit suppresses it;
// without a reason it is not honoured, and a notice says so.
public sealed class SuppressionFilterTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-suppression-repo");
    private static readonly string FileA = Path.Combine(Root, "src", "a.ts");

    private readonly FakeFiles files = new();
    private readonly SuppressionFilter filter;

    public SuppressionFilterTests() => filter = new SuppressionFilter(files, Redactor.Create([]).Value);

    [Theory]
    [InlineData("// tenet-ignore: no-db legacy import, removed in Q3")]
    [InlineData("    # tenet-ignore: no-db legacy import, removed in Q3")]
    [InlineData("\t-- tenet-ignore: no-db legacy import, removed in Q3")]
    [InlineData("/* tenet-ignore: no-db legacy import, removed in Q3 */")]
    [InlineData("<!-- tenet-ignore: no-db legacy import, removed in Q3 -->")]
    [InlineData("; tenet-ignore: no-db legacy import, removed in Q3")]
    [InlineData("//tenet-ignore:no-db   legacy import, removed in Q3   ")]
    [InlineData("//\ttenet-ignore:\tno-db\tlegacy import, removed in Q3\t")]
    public void FR12_ASuppressionWithAReason_DropsTheHit_AndKeepsTheReason(string comment)
    {
        files.Texts[FileA] = $"x\n{comment}\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 3)], new HitFilterContext(Root, null));

        Assert.Empty(outcome.Kept);
        var suppressed = Assert.Single(outcome.Suppressed);
        Assert.Equal(new Hit("no-db", "src/a.ts", 3), suppressed.Hit);
        Assert.Equal("legacy import, removed in Q3", suppressed.Reason.Value);
        Assert.Empty(outcome.Notices);
    }

    // DECISIONS W4-d T4.5 (8): for a partly staged file under --staged, suppressions are read from the staged content,
    // not the working tree.
    [Fact]
    public void FR12_AStagedFile_IsReadFromItsStagedContent_NotTheWorkingTree()
    {
        files.Texts[FileA] = "x\ndb.query()\n";
        var staged = new Dictionary<string, string>(StringComparer.Ordinal) { ["src/a.ts"] = "﻿// tenet-ignore: no-db staged reason\r\ndb.query()\r\n" };

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null, staged));

        Assert.Empty(outcome.Kept);
        Assert.Equal("staged reason", Assert.Single(outcome.Suppressed).Reason.Value);
        Assert.Empty(files.Reads);
    }

    [Theory]
    [InlineData("// tenet-ignore: no-db")]
    [InlineData("// tenet-ignore: no-db    ")]
    [InlineData("/* tenet-ignore: no-db */")]
    [InlineData("<!-- tenet-ignore: no-db -->")]
    public void FR12_ASuppressionWithoutAReason_IsNotHonoured_AndTheNoticeSaysSo(string comment)
    {
        files.Texts[FileA] = $"{comment}\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal([new Hit("no-db", "src/a.ts", 2)], outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Equal([new HitFilterNotice("src/a.ts", 2, "suppression for no-db has no reason; not honoured")], outcome.Notices);
    }

    [Fact]
    public void FR12_TwoHitsUnderOneReasonlessSuppression_GiveOneNotice()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db\ndb.query(); db.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2), new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal(2, outcome.Kept.Count);
        Assert.Single(outcome.Notices);
    }

    [Fact]
    public void FR12_OneCommentNamesOneRule_TheNextWordIsPartOfTheReason()
    {
        files.Texts[FileA] = "// tenet-ignore: a b reason\ndb.query()\n";

        var outcome = filter.Filter([new Hit("a", "src/a.ts", 2), new Hit("b", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal([new Hit("b", "src/a.ts", 2)], outcome.Kept);
        var suppressed = Assert.Single(outcome.Suppressed);
        Assert.Equal(new Hit("a", "src/a.ts", 2), suppressed.Hit);
        Assert.Equal("b reason", suppressed.Reason.Value);
        Assert.Empty(outcome.Notices);
    }

    [Theory]
    [InlineData(500, 500)]
    [InlineData(501, 500)]
    [InlineData(2000, 500)]
    public void FR12_TheReason_IsCappedAt500Characters_AndStillHonoured(int length, int kept)
    {
        var reason = new string('r', length);
        files.Texts[FileA] = $"// tenet-ignore: no-db {reason}\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Empty(outcome.Kept);
        Assert.Equal(new string('r', kept), Assert.Single(outcome.Suppressed).Reason.Value);
    }

    [Fact]
    public void FR12_TheReasonCap_DoesNotSplitASurrogatePair()
    {
        files.Texts[FileA] = $"// tenet-ignore: no-db {new string('r', 499)}\U0001F600tail\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal(new string('r', 499), Assert.Single(outcome.Suppressed).Reason.Value);
    }

    [Fact]
    public void FR12_ASurrogatePairEndingAtTheCap_IsKept()
    {
        files.Texts[FileA] = $"// tenet-ignore: no-db {new string('r', 498)}\U0001F600tail\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal(new string('r', 498) + "\U0001F600", Assert.Single(outcome.Suppressed).Reason.Value);
    }

    [Fact]
    public void FR12_ATabOnlyReason_IsNoReason()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db \t\t\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Equal([new HitFilterNotice("src/a.ts", 2, "suppression for no-db has no reason; not honoured")], outcome.Notices);
    }

    [Fact]
    public void HitsInTwoFiles_ReadEachFileOnce()
    {
        var fileB = Path.Combine(Root, "src", "b.ts");
        files.Texts[FileA] = "x\ndb.query()\ndb.query()\n";
        files.Texts[fileB] = "x\ndb.query()\n";

        filter.Filter(
            [new Hit("no-db", "src/a.ts", 2), new Hit("no-db", "src/b.ts", 2), new Hit("no-db", "src/a.ts", 3)],
            new HitFilterContext(Root, null));

        Assert.Equal([(Root, FileA, 1024 * 1024), (Root, fileB, 1024 * 1024)], files.Reads);
    }

    [Theory]
    [InlineData("// tenet-ignore: no-console legacy")]
    [InlineData("// tenet-ignore: NO-DB legacy")]
    [InlineData("// tenet-ignore: no-db-2 legacy")]
    [InlineData("// TENET-IGNORE: no-db legacy")]
    [InlineData("// tenet-ignore no-db legacy")]
    [InlineData("const s = \"// tenet-ignore: no-db legacy\";")]
    [InlineData("x(); // tenet-ignore: no-db legacy")]
    [InlineData("% tenet-ignore: no-db legacy")]
    [InlineData("// tenet-ignore:")]
    [InlineData("/** tenet-ignore: no-db legacy */")]
    [InlineData("/* tenet-ignore: no-db*/")]
    [InlineData("/* tenet-ignore: no-db*/ legacy")]
    [InlineData("")]
    public void FR12_ALineAboveThatIsNotAMatchingSuppression_KeepsTheHit_WithNoNotice(string line)
    {
        files.Texts[FileA] = $"{line}\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal([new Hit("no-db", "src/a.ts", 2)], outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Empty(outcome.Notices);
    }

    [Fact]
    public void FR12_OnlyTheLineDirectlyAbove_Counts()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db legacy\n\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 3)], new HitFilterContext(Root, null));

        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
    }

    [Fact]
    public void FR12_ACommentOnTheHitsOwnLine_DoesNotCount()
    {
        files.Texts[FileA] = "db.query() // tenet-ignore: no-db legacy\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 1)], new HitFilterContext(Root, null));

        Assert.Single(outcome.Kept);
    }

    [Fact]
    public void FR12_ASuppression_CoversOnlyItsOwnRule()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db legacy\ndb.query(); console.log(1)\n";

        var outcome = filter.Filter(
            [new Hit("no-db", "src/a.ts", 2), new Hit("no-console", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal([new Hit("no-console", "src/a.ts", 2)], outcome.Kept);
        Assert.Equal(new Hit("no-db", "src/a.ts", 2), Assert.Single(outcome.Suppressed).Hit);
    }

    [Fact]
    public void FR12_CrlfLineEndings_AndAByteOrderMark_AreRead()
    {
        files.Texts[FileA] = "\uFEFF// tenet-ignore: no-db legacy\r\ndb.query()\r\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Equal("legacy", Assert.Single(outcome.Suppressed).Reason.Value);
    }

    [Fact]
    public void FR12_TheReason_IsRedacted()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db key AKIAIOSFODNN7EXAMPLE is a test key\ndb.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        var reason = Assert.Single(outcome.Suppressed).Reason.Value;
        Assert.DoesNotContain("AKIAIOSFODNN7EXAMPLE", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void AHitOnTheFirstLine_HasNoLineAbove_AndIsKept()
    {
        files.Texts[FileA] = "db.query()\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 1)], new HitFilterContext(Root, null));

        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Notices);
    }

    [Fact]
    public void AHitPastTheEndOfTheFile_IsKept()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db legacy\n";

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 9)], new HitFilterContext(Root, null));

        Assert.Single(outcome.Kept);
    }

    [Fact]
    public void TheWorkingTreeFile_IsReadOnce_ThroughTheGuard_WithA1MiBLimit()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db legacy\ndb.query()\ndb.query()\n";

        filter.Filter([new Hit("no-db", "src/a.ts", 2), new Hit("no-db", "src/a.ts", 3)], new HitFilterContext(Root, null));

        Assert.Equal([(Root, FileA, 1024 * 1024)], files.Reads);
    }

    [Fact]
    public void NoHits_ReadNoFile()
    {
        var outcome = filter.Filter([], new HitFilterContext(Root, null));

        Assert.Empty(outcome.Kept);
        Assert.Empty(files.Reads);
    }

    [Fact]
    public void AFileThatCannotBeRead_KeepsItsHits_WithOneWarning()
    {
        files.Unreadable.Add(FileA);

        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2), new Hit("no-x", "src/a.ts", 4)], new HitFilterContext(Root, null));

        Assert.Equal(2, outcome.Kept.Count);
        Assert.Equal(
            [new HitFilterNotice("src/a.ts", 0, "could not read src/a.ts to look for tenet-ignore comments; nothing in it is suppressed")],
            outcome.Notices);
    }

    [Fact]
    public void AMissingFile_KeepsItsHits_WithAWarning()
    {
        var outcome = filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Root, null));

        Assert.Single(outcome.Kept);
        Assert.Single(outcome.Notices);
    }
}

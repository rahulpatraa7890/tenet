using Tenet.Checks.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Checks.Tests.HitFilters;

// SPEC.md §7.8 (Details, AI-written suppressions; DECISIONS W4-f T4.6-3 (a)): in an agent hook a tenet-ignore comment on a
// line the current edit wrote is not honoured, so the hit is reported; suppressions on lines the edit did not write count.
public sealed class EditWrittenSuppressionGuardTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-guard-repo");
    private static readonly string FileA = Path.Combine(Root, "src", "a.ts");
    private static readonly HitFilterContext Context = new(Root, null);

    private readonly FakeFiles files = new();
    private readonly SuppressionFilter suppression;

    public EditWrittenSuppressionGuardTests()
    {
        suppression = new SuppressionFilter(files, Redactor.Create([]).Value);
        files.Texts[FileA] = "// tenet-ignore: no-db written by the edit\ndb.query()\n// tenet-ignore: no-db old reason\ndb.query()\n";
    }

    [Fact]
    public void FR12_ASuppressionTheEditWrote_IsNotHonoured_TheHitIsKept()
    {
        var guard = new EditWrittenSuppressionGuard(suppression, ChangedLines.OfEdit("src/a.ts", [1, 2]));

        var outcome = guard.Filter([new Hit("no-db", "src/a.ts", 2)], Context);

        Assert.Equal([new Hit("no-db", "src/a.ts", 2)], outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Equal([new HitFilterNotice("src/a.ts", 2, "suppression for no-db was written in this edit; not honoured")], outcome.Notices);
    }

    // The edit wrote only the comment line: the comment is still not honoured.
    [Fact]
    public void FR12_OnlyTheCommentLineWritten_IsStillNotHonoured()
    {
        var guard = new EditWrittenSuppressionGuard(suppression, ChangedLines.OfEdit("src/a.ts", [1]));

        var outcome = guard.Filter([new Hit("no-db", "src/a.ts", 2)], Context);

        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
    }

    [Fact]
    public void FR12_ASuppressionTheEditDidNotWrite_StillCounts()
    {
        var guard = new EditWrittenSuppressionGuard(suppression, ChangedLines.OfEdit("src/a.ts", [4]));

        var outcome = guard.Filter([new Hit("no-db", "src/a.ts", 4)], Context);

        Assert.Empty(outcome.Kept);
        Assert.Equal("old reason", Assert.Single(outcome.Suppressed).Reason.Value);
        Assert.Empty(outcome.Notices);
    }

    // A Write that created the file wrote every comment in it.
    [Fact]
    public void FR12_AWholeFileEdit_HonoursNoSuppressionInThatFile()
    {
        var guard = new EditWrittenSuppressionGuard(suppression, ChangedLines.OfWholeFile("src/a.ts"));

        var outcome = guard.Filter([new Hit("no-db", "src/a.ts", 2), new Hit("no-db", "src/a.ts", 4)], Context);

        Assert.Equal(2, outcome.Kept.Count);
        Assert.Empty(outcome.Suppressed);
    }

    // The check runner pairs the kept hits with their keys in the order it gave them, so the guard keeps that order.
    [Fact]
    public void FR10_KeptHits_StayInTheirGivenOrder()
    {
        var guard = new EditWrittenSuppressionGuard(suppression, ChangedLines.OfEdit("src/a.ts", [1]));
        Hit[] hits = [new Hit("no-db", "src/a.ts", 4), new Hit("no-db", "src/a.ts", 2), new Hit("no-console", "src/a.ts", 3)];

        var outcome = guard.Filter(hits, Context);

        Assert.Equal([hits[1], hits[2]], outcome.Kept);
        Assert.Equal(hits[0], Assert.Single(outcome.Suppressed).Hit);
    }

    // The inner filter's own notices (a suppression without a reason, an unreadable file) are passed on.
    [Fact]
    public void FR12_TheInnerNotices_ArePassedOn()
    {
        files.Texts[FileA] = "// tenet-ignore: no-db\ndb.query()\n";
        var guard = new EditWrittenSuppressionGuard(suppression, ChangedLines.OfEdit("src/a.ts", [9]));

        var outcome = guard.Filter([new Hit("no-db", "src/a.ts", 2)], Context);

        Assert.Equal([new HitFilterNotice("src/a.ts", 2, "suppression for no-db has no reason; not honoured")], outcome.Notices);
    }
}

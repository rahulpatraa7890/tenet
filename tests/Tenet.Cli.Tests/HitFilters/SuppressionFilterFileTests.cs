using Tenet.Checks.HitFilters;
using Tenet.Cli.Init;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Cli.Tests.HitFilters;

// SuppressionFilter over real working-tree files with the real GuardedFiles (SPEC.md §7.8 step 3; DECISIONS W4-b). The
// files are repository data (R-SEC-9, R-SEC-16): a file over 1 MiB, or a path outside the repository, suppresses nothing.
public sealed class SuppressionFilterFileTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "tenet-tests-suppression-" + Guid.NewGuid().ToString("N"));

    public SuppressionFilterFileTests() => Directory.CreateDirectory(Path.Combine(root, "repo", "src"));

    private string Repo => Path.Combine(root, "repo");

    private static SuppressionFilter Filter => new(new GuardedFiles(), Redactor.Create([]).Value);

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void FR12_ASuppressionInARealFile_DropsTheHit()
    {
        File.WriteAllText(Path.Combine(Repo, "src", "a.ts"), "// tenet-ignore: no-db legacy\ndb.query()\n");

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        Assert.Empty(outcome.Kept);
        Assert.Equal("legacy", Assert.Single(outcome.Suppressed).Reason.Value);
    }

    [Fact]
    public void FR12_AFileOver1MiB_KeepsItsHits_WithTheWarning()
    {
        var text = "// tenet-ignore: no-db legacy\ndb.query()\n";
        File.WriteAllText(Path.Combine(Repo, "src", "a.ts"), text + new string('x', (1024 * 1024) - text.Length + 1));

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Equal(
            [new HitFilterNotice("src/a.ts", 0, "could not read src/a.ts to look for tenet-ignore comments; nothing in it is suppressed")],
            outcome.Notices);
    }

    [Fact]
    public void FR12_AFileOfExactly1MiB_IsRead()
    {
        var text = "// tenet-ignore: no-db legacy\ndb.query()\n";
        File.WriteAllText(Path.Combine(Repo, "src", "a.ts"), text + new string('x', (1024 * 1024) - text.Length));

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        Assert.Single(outcome.Suppressed);
    }

    [Fact]
    public void FR19_AHitPathOutsideTheRepository_IsNotRead_AndSuppressesNothing()
    {
        File.WriteAllText(Path.Combine(root, "outside.ts"), "// tenet-ignore: no-db legacy\ndb.query()\n");

        var outcome = Filter.Filter([new Hit("no-db", "../outside.ts", 2)], new HitFilterContext(Repo, null));

        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Single(outcome.Notices);
    }
}

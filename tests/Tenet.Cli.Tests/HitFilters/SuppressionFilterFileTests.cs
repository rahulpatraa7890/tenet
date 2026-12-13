using Tenet.Checks.HitFilters;
using Tenet.Cli.Init;
using Tenet.Cli.Tests.Init;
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

    public void Dispose()
    {
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Where(entry => entry.LinkTarget is not null)
            .ToList())
        {
            entry.Delete();
        }

        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void FR19_ASymlinkedFile_IsNotRead_AndSuppressesNothing()
    {
        var target = Path.Combine(root, "outside.ts");
        File.WriteAllText(target, "// tenet-ignore: no-db legacy\ndb.query()\n");
        TestLinks.File(Path.Combine(Repo, "src", "a.ts"), target);

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        AssertKeptWithWarning(outcome, "src/a.ts");
    }

    [Fact]
    public void FR19_AFileInALinkedFolder_IsNotRead_AndSuppressesNothing()
    {
        var outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "a.ts"), "// tenet-ignore: no-db legacy\ndb.query()\n");
        TestLinks.Directory(Path.Combine(Repo, "lib"), outside);

        var outcome = Filter.Filter([new Hit("no-db", "lib/a.ts", 2)], new HitFilterContext(Repo, null));

        AssertKeptWithWarning(outcome, "lib/a.ts");
    }

    // GuardedFiles refuses a file that is not valid UTF-8, so nothing in it is suppressed.
    [Fact]
    public void FR19_AFileThatIsNotUtf8_IsNotRead_AndSuppressesNothing()
    {
        byte[] text = [.. "// tenet-ignore: no-db legacy\ndb.query()\n"u8, 0xFF, 0xFE, (byte)'\n'];
        File.WriteAllBytes(Path.Combine(Repo, "src", "a.ts"), text);

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        AssertKeptWithWarning(outcome, "src/a.ts");
    }

    private static void AssertKeptWithWarning(HitFilterOutcome outcome, string file)
    {
        Assert.Single(outcome.Kept);
        Assert.Empty(outcome.Suppressed);
        Assert.Equal(
            [new HitFilterNotice(file, 0, $"could not read {file} to look for tenet-ignore comments; nothing in it is suppressed")],
            outcome.Notices);
    }

    [Fact]
    public void FR12_ASuppressionInARealFile_DropsTheHit()
    {
        File.WriteAllText(Path.Combine(Repo, "src", "a.ts"), "// tenet-ignore: no-db legacy\ndb.query()\n");

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        Assert.Empty(outcome.Kept);
        Assert.Equal("legacy", Assert.Single(outcome.Suppressed).Reason.Value);
    }

    [Fact]
    public void FR12_ARealUtf8FileWithAByteOrderMark_AndANonAsciiReason_DropsTheHit()
    {
        byte[] text = [0xEF, 0xBB, 0xBF, .. "// tenet-ignore: no-db café migration\r\ndb.query()\r\n"u8];
        File.WriteAllBytes(Path.Combine(Repo, "src", "a.ts"), text);

        var outcome = Filter.Filter([new Hit("no-db", "src/a.ts", 2)], new HitFilterContext(Repo, null));

        Assert.Empty(outcome.Kept);
        Assert.Equal("café migration", Assert.Single(outcome.Suppressed).Reason.Value);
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

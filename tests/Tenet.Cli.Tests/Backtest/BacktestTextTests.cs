using Tenet.Cli.Backtest;
using Tenet.Core.Backtests;

namespace Tenet.Cli.Tests.Backtest;

// The text of `tenet backtest` (SPEC.md §7.6; DECISIONS P3-6 (i), (l)): commit ids of 12 characters, never a URL.
public sealed class BacktestTextTests
{
    private const string ShaA = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string ShaB = "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678";

    [Fact]
    public void FR08_TheText_ListsTheCountsTheCatchesAndTheHits()
    {
        var evidence = BacktestEvidence.Create(
            new BacktestWindow(7, 200, false, 0, 0),
            [new PastCatch(ShaA, ShaB, "src/a.ts", 4)],
            [new CurrentHit("src/b.ts", 9, new HitLabel(true, "real")), new CurrentHit("src/c.ts", 2, null)]);

        Assert.Equal(
            [
                "tenet: backtest no-console: 1 past catch(es) in the last 7 commit(s) touching its files; 2 current hit(s).",
                "past catch   a1b2c3d4e5f6  src/a.ts:4  (fixed in b1b2c3d4e5f6)",
                "current hit  src/b.ts:9",
                "current hit  src/c.ts:2",
            ],
            BacktestText.Lines("no-console", evidence));
    }

    [Fact]
    public void FR08_SkipsTheHistoryLimitAndUnlistedEntries_AreEachOneLine()
    {
        var evidence = BacktestEvidence.Create(
            new BacktestWindow(3, 200, true, 1, 2),
            [.. Enumerable.Range(1, 101).Select(line => new PastCatch(ShaA, ShaB, "a.ts", line))],
            [.. Enumerable.Range(1, 1003).Select(line => new CurrentHit("a.ts", line, null))]);

        var lines = BacktestText.Lines("r", evidence);

        Assert.Equal(1 + 100 + 1000 + 3, lines.Count);
        Assert.Equal(
            [
                "tenet: backtest: 1 commit(s) and 2 file(s) were skipped as too large.",
                "tenet: backtest: the history listing reached its 16 MiB limit; older commits were not read.",
                "tenet: backtest: 1 more past catch(es) and 3 more current hit(s) are not listed.",
            ],
            lines.TakeLast(3));
    }

    [Fact]
    public void FR08_NoCommit_IsZeroCommits()
    {
        var lines = BacktestText.Lines("r", BacktestEvidence.Create(new BacktestWindow(0, 200, false, 0, 0), [], []));

        Assert.Equal(["tenet: backtest r: 0 past catch(es) in the last 0 commit(s) touching its files; 0 current hit(s)."], lines);
    }

    [Fact]
    public void FR08_IncompleteCurrentHits_AreSaid()
    {
        var evidence = BacktestEvidence.Create(new BacktestWindow(1, 200, false, 0, 0), [], []) with { CurrentHitsIncomplete = true };

        Assert.Equal(
            "tenet: backtest: not every tracked file could be listed (over 200,000 files, or a folder whose listing is over 1 MiB); current hits may be missing.",
            BacktestText.Lines("r", evidence)[^1]);
    }

    // R-SEC-9: file names come from the repository; a control character is shown as a visible escape, never sent to
    // the terminal.
    [Fact]
    public void FR08_ControlCharactersInFileNames_AreEscaped()
    {
        var evidence = BacktestEvidence.Create(
            new BacktestWindow(1, 200, false, 0, 0),
            [new PastCatch(ShaA, ShaB, "src/\u001b[31m.ts", 1)],
            [new CurrentHit("src/\u001b]0;x\u0007.ts", 2, null)]);

        var lines = BacktestText.Lines("r", evidence);

        Assert.Equal("past catch   a1b2c3d4e5f6  src/\\x1B[31m.ts:1  (fixed in b1b2c3d4e5f6)", lines[1]);
        Assert.Equal("current hit  src/\\x1B]0;x\\x07.ts:2", lines[2]);
    }
}

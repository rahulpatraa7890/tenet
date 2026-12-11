using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Agent.Backtests;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Backtests;

// SPEC.md §7.6 (FR-8; DECISIONS P3-6): fixture repositories with known history, the real hardened git and the pinned
// ast-grep. The rule: no console.log in TypeScript files under src/.
[Trait("Category", "Integration")]
public sealed class BacktesterTests : IAsyncLifetime
{
    private const string NoConsole = """{"pattern": "console.log($$$)"}""";

    private static readonly RuleCheck Rule = BacktestRepository.Rule(NoConsole, "src/**");

    private BacktestRepository repository = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => repository = await BacktestRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §10, FR-8 row: on a fixture repo with known history, past catches and current hits equal the expected counts.
    [Fact]
    public async Task FR08_OnAFixtureRepoWithKnownHistory_PastCatchesAndCurrentHitsEqualTheExpectedCounts()
    {
        var history = await KnownHistoryAsync();

        var evidence = await RunAsync();

        Assert.Equal(
            [
                new PastCatch(history.A1, history.A2, "src/a.ts", 2),
                new PastCatch(history.D1, history.D3, "src/d.ts", 2),
                new PastCatch(history.E1, history.E2, "src/e.ts", 1),
                new PastCatch(history.F1, history.F2, "src/f.ts", 1),
            ],
            evidence.PastCatches);
        Assert.Equal([new CurrentHit("src/b.ts", 1, null), new CurrentHit("src/g.ts", 1, null)], evidence.CurrentHits);
        Assert.Equal((4, 2), (evidence.PastCatchCount, evidence.CurrentHitCount));
        Assert.Equal(new BacktestWindow(CommitsScanned: 11, WindowLimit: 200, HistoryLimitReached: false, SkippedCommits: 0, SkippedFiles: 0), Window(evidence));
    }

    // learning.backtest_commits: only the newest matching commits are read; lines added before the window are not followed.
    [Fact]
    public async Task FR08_OnlyTheLastBacktestCommitsCommitsThatTouchTheRulesFiles_AreRead()
    {
        var history = await KnownHistoryAsync();

        var evidence = await RunAsync(windowLimit: 2);

        Assert.Equal([new PastCatch(history.F1, history.F2, "src/f.ts", 1)], evidence.PastCatches);
        Assert.Equal(2, evidence.CommitsScanned);
        Assert.Equal(2, evidence.CurrentHitCount);
    }

    // DECISIONS P3-6 (c): first-parent history; a merge is diffed against its first parent, so a line the side branch
    // added counts as added by the merge.
    [Fact]
    public async Task FR08_AMergedLine_CountsAsAddedByTheMerge_OnFirstParentHistory()
    {
        repository.Write("src/m.ts", "a();\n");
        await repository.CommitAllAsync("root");
        var main = (await repository.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();
        await repository.GitAsync("checkout", "--quiet", "-b", "side");
        repository.Write("src/m.ts", "a();\nconsole.log(1);\n");
        await repository.CommitAllAsync("side adds a log");
        await repository.GitAsync("checkout", "--quiet", main);
        repository.Write("other.md", "x\n");
        await repository.CommitAllAsync("main moves on");
        await repository.GitAsync("merge", "--quiet", "--no-ff", "-m", "merge", "side");
        var merge = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        repository.Write("src/m.ts", "a();\n");
        var fix = await repository.CommitAllAsync("remove the log");

        var evidence = await RunAsync();

        Assert.Equal([new PastCatch(merge, fix, "src/m.ts", 2)], evidence.PastCatches);
        Assert.Equal(3, evidence.CommitsScanned);
    }

    // DECISIONS P3-6 (e): a changed line whose replacement still hits is not a catch; the replacement is followed instead.
    [Fact]
    public async Task FR08_AChangedLineThatStillHits_IsNotACatch_ButItsReplacementIsFollowed()
    {
        repository.Write("src/a.ts", "console.log(1);\n");
        await repository.CommitAllAsync("add");
        repository.Write("src/a.ts", "x();\nconsole.log(2);\n");
        var changed = await repository.CommitAllAsync("change, still a log");
        repository.Write("src/a.ts", "x();\n");
        var fix = await repository.CommitAllAsync("fix");

        var evidence = await RunAsync();

        Assert.Equal([new PastCatch(changed, fix, "src/a.ts", 2)], evidence.PastCatches);
    }

    // Several hits on one line count once; a file of another language, outside the globs, or untracked is never read.
    [Fact]
    public async Task FR08_HitsOnOneLineCountOnce_AndOtherFilesAreNotRead()
    {
        repository.Write("src/a.ts", "console.log(1); console.log(2);\n");
        repository.Write("src/a.js", "console.log(1);\n");
        repository.Write("lib/a.ts", "console.log(1);\n");
        await repository.CommitAllAsync("add");
        repository.Write("src/a.ts", "x();\n");
        repository.Write("src/a.js", "x();\n");
        repository.Write("lib/a.ts", "x();\n");
        await repository.CommitAllAsync("fix");
        repository.Write("lib/b.ts", "console.log(1);\n");
        await repository.CommitAllAsync("outside the globs");
        repository.Write("src/untracked.ts", "console.log(1);\n");

        var evidence = await RunAsync();

        Assert.Equal(1, evidence.PastCatchCount);
        Assert.Equal(2, evidence.CommitsScanned);
        Assert.Empty(evidence.CurrentHits);
    }

    // Current hits are the working tree's tracked files as they are now, not as committed (DECISIONS P3-6 (g)).
    [Fact]
    public async Task FR08_CurrentHits_AreTheTrackedFilesAsTheyAreInTheWorkingTree()
    {
        repository.Write("src/a.ts", "x();\n");
        repository.Write("src/b.ts", "console.log(1);\n");
        await repository.CommitAllAsync("add");
        repository.Write("src/a.ts", "x();\nconsole.log(1);\n");
        repository.Delete("src/b.ts");

        var evidence = await RunAsync();

        Assert.Equal([new CurrentHit("src/a.ts", 2, null)], evidence.CurrentHits);
    }

    [Fact]
    public async Task FR08_ARepositoryWithNoCommit_HasNoPastCatches_AndStillHasCurrentHits()
    {
        repository.Write("src/a.ts", "console.log(1);\n");
        await repository.GitAsync("add", "--all");

        var evidence = await RunAsync();

        Assert.Equal((0, 0), (evidence.CommitsScanned, evidence.PastCatchCount));
        Assert.Equal([new CurrentHit("src/a.ts", 1, null)], evidence.CurrentHits);
    }

    // DECISIONS P3-6 (f): a file version over 1 MiB is skipped and counted, and the lines followed in it are dropped.
    [Fact]
    public async Task RSec16_AFileVersionOverTheLimit_IsSkippedAndCounted()
    {
        repository.Write("src/a.ts", "console.log(1);\n");
        await repository.CommitAllAsync("add");
        repository.Write("src/a.ts", "x();\n" + new string('/', 200) + "\n");
        await repository.CommitAllAsync("fix, and too large");

        var evidence = await RunAsync(limits: BacktestLimits.Default with { FileBytes = 100 });

        Assert.Equal(0, evidence.PastCatchCount);
        Assert.Equal(1, evidence.SkippedFiles);
    }

    // DECISIONS P3-6 (f): a commit whose diff is over the limit is skipped, logged and counted.
    [Fact]
    public async Task RSec16_ACommitWhoseDiffIsOverTheLimit_IsSkippedLoggedAndCounted()
    {
        repository.Write("src/a.ts", "console.log(1);\n");
        await repository.CommitAllAsync("add");
        repository.Write("src/a.ts", string.Concat(Enumerable.Repeat("x();\n", 100)));
        await repository.CommitAllAsync("fix, with a large diff");
        var logger = new RecordingLogger();

        var evidence = await RunAsync(limits: BacktestLimits.Default with { DiffBytes = 300 }, logger: logger);

        Assert.Equal(0, evidence.PastCatchCount);
        Assert.Equal(1, evidence.SkippedCommits);
        Assert.Single(logger.Lines);
    }

    // DECISIONS P3-6 (c): the history listing stops at its limit; the evidence says so and it is not a failure.
    [Fact]
    public async Task RSec16_TheHistoryListingLimit_IsRecorded_AndIsNotAFailure()
    {
        for (var i = 0; i < 6; i++)
        {
            repository.Write("src/a.ts", $"x({i});\n");
            await repository.CommitAllAsync($"c{i}");
        }

        var evidence = await RunAsync(limits: BacktestLimits.Default with { HistoryBytes = 400, HistoryPage = 2 });

        Assert.True(evidence.HistoryLimitReached);
        Assert.InRange(evidence.CommitsScanned, 1, 5);
    }

    // DECISIONS P3-6 (t): a listing over one page's limit is read again folder by folder, so every current hit is found.
    [Fact]
    public async Task RSec16_AnIndexListingOverOnePage_IsReadInPages_AndFindsEveryHit()
    {
        string[] files = ["src/a.ts", "src/x/b.ts", "src/x/y/c.ts", "src/z/d.ts", "lib/e.ts", "top.ts"];
        foreach (var file in files)
        {
            repository.Write(file, "console.log(1);\n");
        }

        await repository.CommitAllAsync("add");

        // One index record is about 60 bytes: a page of 250 bytes holds a few, never the whole listing.
        var evidence = await RunAsync(limits: BacktestLimits.Default with { IndexPageBytes = 250 });

        Assert.False(evidence.CurrentHitsIncomplete);
        Assert.Equal(
            ["src/a.ts", "src/x/b.ts", "src/x/y/c.ts", "src/z/d.ts"],
            evidence.CurrentHits.Select(hit => hit.File));
    }

    // DECISIONS P3-6 (t): past the overall file limit the listing stops; the hits found so far are kept, and the
    // evidence says the current hits are incomplete. Not a failure.
    [Fact]
    public async Task RSec16_PastTheTrackedFileLimit_CurrentHitsAreIncomplete_AndNotAFailure()
    {
        foreach (var file in new[] { "src/a.ts", "src/b.ts", "src/c.ts" })
        {
            repository.Write(file, "console.log(1);\n");
        }

        await repository.CommitAllAsync("add");

        var evidence = await RunAsync(limits: BacktestLimits.Default with { MaxTrackedFiles = 2 });

        Assert.True(evidence.CurrentHitsIncomplete);
        Assert.Equal(2, evidence.CurrentHitCount);
    }

    // DECISIONS P3-6 (t): a page still over its limit (here every page) is recorded as incomplete, not a failure.
    [Fact]
    public async Task RSec16_APageStillOverItsLimit_MakesCurrentHitsIncomplete_AndIsNotAFailure()
    {
        repository.Write("src/a.ts", "console.log(1);\n");
        await repository.CommitAllAsync("add");

        var evidence = await RunAsync(limits: BacktestLimits.Default with { IndexPageBytes = 10 });

        Assert.True(evidence.CurrentHitsIncomplete);
        Assert.Empty(evidence.CurrentHits);
        Assert.Equal(1, evidence.CommitsScanned);
    }

    [Fact]
    public async Task FR08_ARuleTheEngineRejects_FailsTheBacktest()
    {
        repository.Write("src/a.ts", "x();\n");
        await repository.CommitAllAsync("add");

        var result = await Backtester(200, BacktestLimits.Default, NullLogger<Backtester>.Instance)
            .RunAsync(BacktestRepository.Rule("""{"nonsense": 1}""", "src/**"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, result.Error.Code);
    }

    private static BacktestWindow Window(BacktestEvidence evidence) => new(
        evidence.CommitsScanned, evidence.WindowLimit, evidence.HistoryLimitReached, evidence.SkippedCommits, evidence.SkippedFiles);

    private async Task<BacktestEvidence> RunAsync(int windowLimit = 200, BacktestLimits? limits = null, ILogger<Backtester>? logger = null)
    {
        var result = await Backtester(windowLimit, limits ?? BacktestLimits.Default, logger ?? NullLogger<Backtester>.Instance).RunAsync(Rule, Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    private Backtester Backtester(int windowLimit, BacktestLimits limits, ILogger<Backtester> logger)
    {
        var git = repository.Client();
        return new Backtester(git, git, repository.Index(), repository.Engine(), repository.Root, windowLimit, logger, limits);
    }

    // The fixture history of the FR-8 row. Each line names what it does to the rule's hits.
    private async Task<KnownHistory> KnownHistoryAsync()
    {
        repository.Write("src/a.ts", "const x = 1;\nconsole.log(x);\n");
        repository.Write("docs/readme.md", "# readme\n");
        var a1 = await repository.CommitAllAsync("a.ts adds a log on line 2");
        repository.Write("src/a.ts", "const x = 1;\n");
        var a2 = await repository.CommitAllAsync("a.ts removes it: a catch");
        repository.Write("docs/readme.md", "# readme, changed\n");
        repository.Write("lib/c.ts", "console.log(1);\n");
        await repository.CommitAllAsync("outside the globs: not in the window");
        repository.Write("src/b.ts", "console.log('b');\nfoo();\n");
        await repository.CommitAllAsync("b.ts adds a log");
        repository.Write("src/b.ts", "console.log('B');\nfoo();\n");
        await repository.CommitAllAsync("b.ts changes it, still a log: no catch; a current hit");
        repository.Write("src/d.ts", "a();\nconsole.log(1);\n");
        var d1 = await repository.CommitAllAsync("d.ts adds a log on line 2");
        repository.Write("src/d.ts", "z();\nz();\na();\nconsole.log(1);\n");
        await repository.CommitAllAsync("d.ts moves it to line 4");
        repository.Write("src/d.ts", "z();\nz();\na();\nlogger.info(1);\n");
        var d3 = await repository.CommitAllAsync("d.ts replaces it: a catch");
        repository.Write("src/e.ts", "console.log(1);\n");
        var e1 = await repository.CommitAllAsync("e.ts adds a log");
        repository.Delete("src/e.ts");
        var e2 = await repository.CommitAllAsync("e.ts is deleted: a catch");
        repository.Write("src/f.ts", "console.log(2);\n");
        var f1 = await repository.CommitAllAsync("f.ts adds a log");
        await repository.GitAsync("mv", "src/f.ts", "src/g.ts");
        var f2 = await repository.CommitAllAsync("f.ts is renamed to g.ts: a catch, and a current hit in g.ts");
        repository.Write("src/u.ts", "console.log(1);\n");
        return new KnownHistory(a1, a2, d1, d3, e1, e2, f1, f2);
    }

    private sealed record KnownHistory(string A1, string A2, string D1, string D3, string E1, string E2, string F1, string F2);

    private sealed class RecordingLogger : ILogger<Backtester>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}

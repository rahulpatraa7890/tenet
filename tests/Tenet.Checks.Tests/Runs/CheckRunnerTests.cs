using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tenet.Checks.HitFilters;
using Tenet.Checks.Runs;
using Tenet.Checks.Tests.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.Runs;

// SPEC.md §7.8 (FR-10, FR-12, FR-17): effective modes, one engine run, the hit filters, violations recorded once per rule,
// file, session, source, content hash and occurrence, reporting from the filtered hits, fixed detection and unused
// suppressions (DECISIONS W4-d T4.3, W4-e T4.3, T4.3-1, W4-f T4.3-2 … T4.3-5).
public sealed class CheckRunnerTests
{
    private const string Session = "5b1f0c1e-0000-4000-8000-000000000001";
    private const string OtherSession = "5b1f0c1e-0000-4000-8000-000000000002";
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-runner-repo");

    private readonly FakeEngine engine = new();
    private readonly FakeFiles files = new();
    private readonly MemoryViolationStore store = new();
    private readonly FakeHealthStore health = new();
    private readonly RecordingLogger logger = new();
    private readonly IRedactor redactor = Redactor.Create([]).Value;
    private readonly CheckRunner runner;

    public CheckRunnerTests() => runner = new CheckRunner(
        engine,
        new HitFilterChain([new ChangedLinesFilter(), new SuppressionFilter(files, redactor)]),
        store,
        health,
        files,
        redactor,
        new FixedClock(Now),
        logger);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR10_AWarnHit_IsRecordedOpen_AndReported()
    {
        Write("src/a.ts", "x\ndb.query()   \n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 2));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        var row = Assert.Single(store.Rows);
        Assert.Equal(
            new Violation(row.Id, "no-db", RuleMode.Warn, "claude-opus", AiTool.ClaudeCode, ViolationSource.Hook, Session, "src/a.ts", 2,
                Hash("db.query()\n"), 0, Now, ViolationStatus.Open, null),
            row);
        var reported = Assert.Single(result.Reported);
        Assert.Equal(RuleMode.Warn, reported.Mode);
        Assert.Equal((row.Id, "no-db", "src/a.ts", 2, "Use a repository."),
            (reported.Item.ViolationId, reported.Item.RuleId, reported.Item.File.Value, reported.Item.Line, reported.Item.Message.Value));
        Assert.Equal(["no-db"], result.CheckedRuleIds);
    }

    // SPEC.md §7.8 step 2, §4.3; DECISIONS W4-f T4.15-1, T4.3-6: a rule with check.fix runs with its fix, and the hit's
    // concrete replacement comes back with the reported violation.
    [Fact]
    public async Task FR24_ARuleWithAFix_RunsWithIt_AndItsReplacementIsReported()
    {
        Write("src/a.ts", "db.query()\nconsole.log(1)\n");
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 1, "repo.query()"), new Hit("no-console", "src/a.ts", 2)]);

        var result = await RunAsync(Request(
            [Rule("no-db", RuleMode.Warn) with { Fix = "repo.query()" }, Rule("no-console", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal(["repo.query()", null], Assert.Single(engine.Runs).Rules.Select(rule => rule.Fix));
        Assert.Equal(
            [("no-db", "repo.query()"), ("no-console", (string?)null)],
            result.Reported.Select(violation => (violation.Item.RuleId, violation.Replacement)).OrderByDescending(entry => entry.RuleId));
    }

    [Fact]
    public async Task FR17_AShadowHit_IsRecorded_ButNotReported()
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Shadow)], "src/a.ts"));

        Assert.Equal(RuleMode.Shadow, Assert.Single(store.Rows).Mode);
        Assert.Empty(result.Reported);
    }

    [Fact]
    public async Task FR17_AnOffRule_IsNotRun_AndNoFileMeansNoEngineStart()
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Off)], "src/a.ts"));

        Assert.Empty(engine.Runs);
        Assert.Empty(store.Rows);
        Assert.Empty(result.Reported);
        Assert.Empty(result.CheckedRuleIds);
    }

    // SPEC.md §7.8 step 1: rules whose globs match a target file run, once, on the files some rule matches.
    [Fact]
    public async Task FR10_TheEngineRunsOnce_WithTheRulesAndFilesTheGlobsMatch()
    {
        var rules = new[] { Rule("no-db", RuleMode.Warn), Rule("no-css", RuleMode.Warn, ["styles/**/*.ts"]) };

        await RunAsync(Request(rules, "src/a.ts", "docs/readme.md", "src/b.ts"));

        var run = Assert.Single(engine.Runs);
        Assert.Equal(["no-db"], run.Rules.Select(rule => rule.RuleId));
        Assert.Equal(["src/a.ts", "src/b.ts"], run.Files);
    }

    // SPEC.md §7.8 step 1, §7.12: a local demotion lowers a rule's mode and never raises it; CI uses the rule file's mode.
    [Theory]
    [InlineData(RuleMode.Block, RuleMode.Warn, ViolationSource.Hook, RuleMode.Warn)]
    [InlineData(RuleMode.Block, RuleMode.Shadow, ViolationSource.Check, RuleMode.Shadow)]
    [InlineData(RuleMode.Shadow, RuleMode.Warn, ViolationSource.PreCommit, RuleMode.Shadow)]
    [InlineData(RuleMode.Block, RuleMode.Warn, ViolationSource.Ci, RuleMode.Block)]
    public async Task FR17_ALocalDemotion_GivesTheEffectiveMode(RuleMode fileMode, RuleMode demotedTo, ViolationSource source, RuleMode expected)
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));
        health.Demotions.Add(new RuleLocalDemotion("no-db", demotedTo, 0.5, 10, Now.AddDays(-1)));

        await RunAsync(Request([Rule("no-db", fileMode)], "src/a.ts") with { Source = source, SessionId = null });

        Assert.Equal(expected, Assert.Single(store.Rows).Mode);
        Assert.Equal(source == ViolationSource.Ci ? 0 : 1, health.Reads);
    }

    // DECISIONS W4-f T4.3-2: the hash is the SHA-256 of the redacted line, trailing whitespace trimmed, with an LF.
    [Fact]
    public async Task FR10_TheContentHash_IsTakenOverTheRedactedLine()
    {
        const string Line = "const key = \"sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789\";";
        Write("src/a.ts", Line + " \t\r\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));

        await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        var redacted = redactor.Redact(Line).Value;
        Assert.NotEqual(Line, redacted);
        Assert.Equal(Hash(redacted + "\n"), Assert.Single(store.Rows).ContentHash);
    }

    // DECISIONS T4.3-1: identical lines in one file stay distinct by their occurrence, in line order.
    [Fact]
    public async Task FR10_IdenticalLines_AreKeptApart_ByOccurrence()
    {
        Write("src/a.ts", "db.query()\nx\ndb.query()\n");
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 3), new Hit("no-db", "src/a.ts", 1)]);

        await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal([(1, 0), (3, 1)], store.Rows.Select(row => (row.Line, row.Occurrence)).Order());
    }

    [Fact]
    public async Task FR10_TwoMatchesOnOneLine_AreTwoViolations()
    {
        Write("src/a.ts", "db.query(); db.query()\n");
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 1), new Hit("no-db", "src/a.ts", 1)]);

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal([0, 1], store.Rows.Select(row => row.Occurrence).Order());
        Assert.Equal(2, result.Reported.Select(violation => violation.Item.ViolationId).Distinct().Count());
    }

    // DECISIONS T4.3-1 (i): the occurrence is counted before the hit filters, so it does not change with them.
    [Fact]
    public async Task FR10_TheOccurrence_IsCountedBeforeTheHitFilters()
    {
        Write("src/a.ts", "db.query()\nx\ndb.query()\n");
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 1), new Hit("no-db", "src/a.ts", 3)]);

        await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts") with { ChangedLines = Changed("src/a.ts", 3, 1) });

        Assert.Equal((3, 1), (Assert.Single(store.Rows).Line, store.Rows[0].Occurrence));
    }

    // SPEC.md §7.8 step 6: a second check of the same content stores nothing new and returns the same result; a line moved
    // by an edit above it keeps its row.
    [Fact]
    public async Task FR10_ASecondCheckOfTheSameContent_StoresNothingNew_AndReturnsTheSameResult()
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));
        var request = Request([Rule("no-db", RuleMode.Block)], "src/a.ts");

        var first = await RunAsync(request);
        var second = await RunAsync(request);
        Write("src/a.ts", "x\ndb.query()\n");
        engine.Hits[0] = new Hit("no-db", "src/a.ts", 2);
        var moved = await RunAsync(request);

        Assert.Equal(Shown(first), Shown(second));
        var row = Assert.Single(store.Rows);
        Assert.Equal((2, ViolationStatus.Open), (row.Line, row.Status));
        Assert.Equal((row.Id, 2), (Assert.Single(moved.Reported).Item.ViolationId, moved.Reported[0].Item.Line));
    }

    // DECISIONS W4-f T4.3-2: an unreadable file still reports its hit, with the hash of the empty string, and logs one warning.
    [Fact]
    public async Task FR10_AHitInAFileThatCannotBeRead_IsStillReported_WithTheEmptyHash_AndOneWarning()
    {
        files.Unreadable.Add(Full("src/a.ts"));
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 1), new Hit("no-db", "src/a.ts", 2)]);

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal(2, result.Reported.Count);
        Assert.All(store.Rows, row => Assert.Equal(Hash(string.Empty), row.ContentHash));
        Assert.Equal([0, 1], store.Rows.Select(row => row.Occurrence));
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    // DECISIONS T4.3-9 (b): a hit on a line past the end of the file as read gets the empty-string hash, with no warning.
    [Fact]
    public async Task FR10_AHitPastTheEndOfTheFile_GetsTheEmptyHash_WithoutAWarning()
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 1), new Hit("no-db", "src/a.ts", 9)]);

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal(2, result.Reported.Count);
        Assert.Equal(
            [(1, Hash("db.query()\n")), (9, Hash(string.Empty))],
            store.Rows.Select(row => (row.Line, row.ContentHash)).OrderBy(entry => entry.Line));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task FR12_ASuppressedHit_IsRecordedSuppressed_WithItsReason_AndNotReported()
    {
        Write("src/a.ts", "// tenet-ignore: no-db legacy import\ndb.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 2));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Block)], "src/a.ts"));

        var row = Assert.Single(store.Rows);
        Assert.Equal((ViolationStatus.Suppressed, "legacy import"), (row.Status, row.Reason));
        Assert.Empty(result.Reported);
    }

    // DECISIONS W4-f T4.3-3, W4-e: a stored suppressed, bypassed or fixed row whose hit is reported again moves back to open.
    [Theory]
    [InlineData(ViolationStatus.Suppressed)]
    [InlineData(ViolationStatus.Bypassed)]
    [InlineData(ViolationStatus.Fixed)]
    public async Task FR12_AStoredRowWhoseHitIsReportedAgain_MovesBackToOpen(ViolationStatus stored)
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));
        var seeded = store.Seed(Row(stored));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Block)], "src/a.ts"));

        Assert.Equal(ViolationStatus.Open, Assert.Single(store.Rows).Status);
        Assert.Equal(seeded.Id, Assert.Single(result.Reported).Item.ViolationId);
    }

    [Fact]
    public async Task FR12_AStoredOpenRowWhoseHitIsNowSuppressed_MovesToSuppressed()
    {
        Write("src/a.ts", "// tenet-ignore: no-db legacy import\ndb.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 2));
        store.Seed(Row(ViolationStatus.Open) with { Line = 2 });

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Block)], "src/a.ts"));

        Assert.Equal((ViolationStatus.Suppressed, "legacy import"), (Assert.Single(store.Rows).Status, store.Rows[0].Reason));
        Assert.Empty(result.Reported);
    }

    // DECISIONS W4-d T4.3 (3): a hit whose rule, file and content hash match a wrong or not_wanted mark, in any session or
    // source, is neither reported nor recorded; CI ignores local marks.
    [Theory]
    [InlineData(ViolationStatus.Wrong, ViolationSource.Hook, 0)]
    [InlineData(ViolationStatus.NotWanted, ViolationSource.Check, 0)]
    [InlineData(ViolationStatus.Wrong, ViolationSource.Ci, 1)]
    public async Task FR12_AHitMarkedAFalseAlarm_IsNeitherReportedNorRecorded_ExceptInCi(ViolationStatus mark, ViolationSource source, int reported)
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));
        store.Seed(Row(mark) with { Source = ViolationSource.PreCommit, SessionId = OtherSession, Occurrence = 3 });

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Block)], "src/a.ts") with { Source = source });

        Assert.Equal(reported, result.Reported.Count);
        Assert.Equal(1 + reported, store.Rows.Count);
    }

    // SPEC.md §7.8 step 7: an open violation of the same rule, file, source and session that no longer appears is fixed.
    [Fact]
    public async Task FR10_AnOpenViolationThatNoLongerAppears_IsFixed_OnlyInItsSourceAndSession()
    {
        Write("src/a.ts", "ok()\n");
        var gone = store.Seed(Row(ViolationStatus.Open));
        store.Seed(Row(ViolationStatus.Open) with { SessionId = OtherSession });
        store.Seed(Row(ViolationStatus.Open) with { Source = ViolationSource.PreCommit, SessionId = null });
        store.Seed(Row(ViolationStatus.Open) with { File = "src/b.ts" });

        await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal(ViolationStatus.Fixed, store.Rows.Single(row => row.Id == gone.Id).Status);
        Assert.Equal(3, store.Rows.Count(row => row.Status == ViolationStatus.Open));
    }

    // DECISIONS W4-d T4.3 (1), T4.3-1 (ii): fixed detection compares against the hits before any filter, by content hash and
    // occurrence.
    [Fact]
    public async Task FR10_FixedDetection_UsesTheHitsBeforeTheFilters_ByHashAndOccurrence()
    {
        Write("src/a.ts", "db.query()\nx\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));
        var stillThere = store.Seed(Row(ViolationStatus.Open));
        var secondCopyGone = store.Seed(Row(ViolationStatus.Open) with { Line = 3, Occurrence = 1 });

        await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts") with { ChangedLines = Changed("src/a.ts", 2, 1) });

        Assert.Equal(ViolationStatus.Open, store.Rows.Single(row => row.Id == stillThere.Id).Status);
        Assert.Equal(ViolationStatus.Fixed, store.Rows.Single(row => row.Id == secondCopyGone.Id).Status);
    }

    // A rule the run did not check (now off) leaves its open violations alone.
    [Fact]
    public async Task FR10_FixedDetection_LeavesTheViolationsOfRulesNotChecked()
    {
        Write("src/a.ts", "ok()\n");
        store.Seed(Row(ViolationStatus.Open));

        await RunAsync(Request([Rule("no-db", RuleMode.Off), Rule("no-css", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal(ViolationStatus.Open, Assert.Single(store.Rows).Status);
    }

    [Fact]
    public async Task FR11_ReportedViolations_AreOrderedByFileLineAndRuleId()
    {
        Write("src/a.ts", "a\nb\n");
        Write("src/B.ts", "a\n");
        engine.Hits.AddRange(
        [
            new Hit("no-db", "src/a.ts", 2), new Hit("no-css", "src/a.ts", 2), new Hit("no-db", "src/a.ts", 1),
            new Hit("no-db", "src/B.ts", 1),
        ]);

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn), Rule("no-css", RuleMode.Block)], "src/a.ts", "src/B.ts"));

        Assert.Equal(
            [("src/B.ts", 1, "no-db"), ("src/a.ts", 1, "no-db"), ("src/a.ts", 2, "no-css"), ("src/a.ts", 2, "no-db")],
            result.Reported.Select(violation => (violation.Item.File.Value, violation.Item.Line, violation.Item.RuleId)));
        Assert.Equal(["no-css", "no-db"], result.CheckedRuleIds.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task FR12_TheHitFiltersNotices_AreReturned()
    {
        Write("src/a.ts", "// tenet-ignore: no-db\ndb.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 2));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Equal([new HitFilterNotice("src/a.ts", 2, "suppression for no-db has no reason; not honoured")], result.Notices);
        Assert.Single(result.Reported);
    }

    [Fact]
    public async Task FR10_AnEngineFailure_IsTheResultsFailure_AndRecordsNothing()
    {
        Write("src/a.ts", "db.query()\n");
        engine.Failure = new Error(ErrorCode.CheckEngineFailed, "ast-grep failed");

        var result = await runner.RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"), Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Equal(0, store.RecordCalls);
    }

    // A hit of a rule the run did not give the engine cannot be trusted: CheckEngineFailed, nothing recorded.
    [Fact]
    public async Task FR10_AHitOfARuleTheEngineWasNotGiven_IsCheckEngineFailed_AndRecordsNothing()
    {
        Write("src/a.ts", "db.query()\n");
        engine.UnrequestedHits.Add(new Hit("not-asked", "src/a.ts", 1));

        var result = await runner.RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"), Token);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
        Assert.Equal(0, store.RecordCalls);
    }

    // SPEC.md §7.8 step 8; DECISIONS W4-d T4.3 (4), W4-f T4.3-4: under --all, a tenet-ignore comment whose rule no longer
    // matches the next line is reported; an unknown rule id is reported, an off rule is not.
    [Fact]
    public async Task FR12_UnderAll_UnusedSuppressions_AreReported()
    {
        Write(
            "src/a.ts",
            "// tenet-ignore: no-db still used\ndb.query()\n// tenet-ignore: no-db stale\nok()\n"
            + "// tenet-ignore: gone-rule old\nok()\n// tenet-ignore: no-eval off rule\neval(x)\n");
        Write("src/b.ts", "# tenet-ignore: no-db stale too\nok()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 2));

        var result = await RunAsync(
            Request([Rule("no-db", RuleMode.Warn), Rule("no-eval", RuleMode.Off)], "src/a.ts", "src/b.ts", "docs/c.md") with
            {
                ChangedLines = null,
                FindUnusedSuppressions = true,
            });

        Assert.Equal(
            [new UnusedSuppression("src/a.ts", 3, "no-db"), new UnusedSuppression("src/a.ts", 5, "gone-rule"), new UnusedSuppression("src/b.ts", 1, "no-db")],
            result.UnusedSuppressions);
        Assert.DoesNotContain(files.Reads, read => read.Path == Full("docs/c.md"));
    }

    [Fact]
    public async Task FR12_WithoutAll_NoUnusedSuppressionsAreLookedFor()
    {
        Write("src/a.ts", "// tenet-ignore: no-db stale\nok()\n");

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"));

        Assert.Empty(result.UnusedSuppressions);
    }

    [Fact]
    public async Task FR12_UnderAll_AFileThatCannotBeRead_GivesANotice()
    {
        files.Unreadable.Add(Full("src/a.ts"));

        var result = await RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts") with { FindUnusedSuppressions = true });

        Assert.Equal([new HitFilterNotice("src/a.ts", 0, "could not read src/a.ts to look for unused tenet-ignore comments")], result.Notices);
        Assert.Contains(files.Reads, read => read.Path == Full("src/a.ts") && read.MaxBytes == SuppressionFilter.MaxFileBytes);
    }

    // SPEC.md §7.9 (pre-commit and tenet check; DECISIONS W4-f T5.1-1, T4.6): with an attributor, each violation is stored
    // with the model the attributor gives for its hit, asked with the redacted file and the line as its hash reads it.
    [Fact]
    public async Task FR13_WithAnAttributor_EachViolationGetsTheModelOfItsHit()
    {
        var aws = "AKIA" + new string('Q', 16);
        Write("src/a.ts", $"db.query(\"{aws}\")   \nx\ndb.query()\n");
        engine.Hits.AddRange([new Hit("no-db", "src/a.ts", 1), new Hit("no-db", "src/a.ts", 3)]);
        var attributor = new LineModelAttributor(new Dictionary<string, string> { ["db.query()"] = "claude-haiku-5-5" });
        var attributed = new CheckRunner(
            engine,
            new HitFilterChain([new ChangedLinesFilter(), new SuppressionFilter(files, redactor)]),
            store,
            health,
            files,
            redactor,
            new FixedClock(Now),
            logger,
            attributor);

        var result = await attributed.RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts") with { SessionId = null }, Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [(1, "unknown"), (3, "claude-haiku-5-5")],
            store.Rows.OrderBy(row => row.Line).Select(row => (row.Line, row.Model)));
        Assert.Equal(
            [("src/a.ts", "db.query(\"[REDACTED:aws-key]\")"), ("src/a.ts", "db.query()")],
            attributor.Asked.Select(input => (input.File.Value, input.Line.Value)).OrderBy(entry => entry.Item2, StringComparer.Ordinal));
    }

    // An attributor failure is the run's failure: the enforcement point decides what it means (DECISIONS T5.1-b).
    [Fact]
    public async Task FR13_AnAttributorFailure_IsTheRunsFailure_AndRecordsNothing()
    {
        Write("src/a.ts", "db.query()\n");
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 1));
        var attributed = new CheckRunner(
            engine,
            new HitFilterChain([new ChangedLinesFilter(), new SuppressionFilter(files, redactor)]),
            store,
            health,
            files,
            redactor,
            new FixedClock(Now),
            logger,
            new FailingAttributor());

        var result = await attributed.RunAsync(Request([Rule("no-db", RuleMode.Warn)], "src/a.ts"), Token);

        Assert.Equal(ErrorCode.DatabaseBusy, result.Error.Code);
        Assert.Empty(store.Rows);
    }

    private sealed class LineModelAttributor(Dictionary<string, string> models) : Tenet.Core.Profiles.IModelAttributor
    {
        public List<Tenet.Core.Profiles.ModelAttributionInput> Asked { get; } = [];

        public Task<Result<string>> AttributeAsync(Tenet.Core.Profiles.ModelAttributionInput input, CancellationToken cancellationToken)
        {
            Asked.Add(input);
            return Task.FromResult(Result<string>.Success(models.GetValueOrDefault(input.Line.Value, "unknown")));
        }
    }

    private sealed class FailingAttributor : Tenet.Core.Profiles.IModelAttributor
    {
        public Task<Result<string>> AttributeAsync(Tenet.Core.Profiles.ModelAttributionInput input, CancellationToken cancellationToken) =>
            Task.FromResult(Result<string>.Failure(new Error(ErrorCode.DatabaseBusy, "busy")));
    }

    private async Task<CheckRunResult> RunAsync(CheckRunRequest request)
    {
        var result = await runner.RunAsync(request, Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    private CheckRunRequest Request(IReadOnlyList<RuleFile> rules, params string[] targets) => new(
        Root, rules, targets, null, ViolationSource.Hook, Session, AiTool.ClaudeCode, redactor.Redact("claude-opus"), false);

    private static RuleFile Rule(string id, RuleMode mode, IReadOnlyList<string>? globs = null)
    {
        using var document = JsonDocument.Parse("""{"pattern": "db.query()"}""");
        return new RuleFile(
            id, "s", "r", mode, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 15),
            new RuleCheck(id, "typescript", globs ?? ["src/**/*.ts"], document.RootElement.Clone()), null, "Use a repository.");
    }

    private static Violation Row(ViolationStatus status) => new(
        0, "no-db", RuleMode.Block, "claude-opus", AiTool.ClaudeCode, ViolationSource.Hook, Session, "src/a.ts", 1,
        Hash("db.query()\n"), 0, Now.AddHours(-1), status,
        status is ViolationStatus.Suppressed or ViolationStatus.Bypassed ? "earlier" : null);

    private static ChangedLines Changed(string file, int start, int count) => ChangedLines.FromDiff([new DiffHunk(file, start, count)], [file], []);

    private static IEnumerable<(long, string, string, int, string, RuleMode)> Shown(CheckRunResult result) => result.Reported.Select(
        violation => (violation.Item.ViolationId, violation.Item.RuleId, violation.Item.File.Value, violation.Item.Line, violation.Item.Message.Value,
            violation.Mode));

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string Full(string file) => Path.Combine(Root, file.Replace('/', Path.DirectorySeparatorChar));

    private void Write(string file, string text) => files.Texts[Full(file)] = text;
}

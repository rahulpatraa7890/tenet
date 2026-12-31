using System.Globalization;
using System.Text.Json;
using Tenet.Cli.Profiles;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Profiles.Scorecards;

namespace Tenet.Cli.Tests.Profiles;

/// <summary>
/// <c>tenet profiles --scorecard [--format text|json]</c> (SPEC.md §2, §4, §7.21, §10 FR-26; DECISIONS T5.6-a) from a real
/// database and real rule files to the output, with a fixed clock (R-TEST-4).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ScorecardVerbTests : IDisposable
{
    private const string Basis =
        "Compared only on AI edits that a warn or block rule covers; rules added or changed in this time, different kinds of files and sub-agent edits can distort this.\n";

    private const string NoRanking = "Models are often used for different tasks, so no overall ranking is given.\n";
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Approved = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly Redactor redactor = Redactor.Create([]).Value;
    private int line;

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // SPEC.md §10 FR-26. opus has 100 live edits since the approval and 50 from before it; the 500 history edits count
    // nowhere. Its breaks of no-db: one seen by a hook and later a check, one at the first instant of the approval day,
    // one the tick before it (in the total only, T5.6-a5) one marked wrong (none) and two only pre-commit or a check
    // saw (none, T5.6-b1). Intervals: 3 breaks 0.6187-8.7673, 2 breaks 0.2422-7.2247, 20 breaks 12.2165-30.8884.
    // haiku's one break is of a rule that is deleted (in the total only).
    [Fact]
    public async Task FR26_Text_FromTheDatabase_HasTheExpectedNumbers()
    {
        await SeedAcceptanceAsync();

        var (exitCode, stdout, stderr) = await ScorecardAsync(null, ProfilesFormat.Text);

        Assert.Equal(
            "tenet: model scorecard over the last 30 days, breaks per 100 AI edits.\n"
            + "all rules\n"
            + "  haiku  edits 49  breaks 1  not enough data\n"
            + "  opus  edits 150  breaks 3  rate 2.00  95 % interval 0.41 to 5.84\n"
            + "  sonnet  edits 100  breaks 20  rate 20.00  95 % interval 12.22 to 30.89\n"
            + "\n"
            + "rule no-db\n"
            + "  haiku  edits 49  breaks 0  not enough data\n"
            + "  opus  edits 100  breaks 2  rate 2.00  95 % interval 0.24 to 7.22\n"
            + "  sonnet  edits 100  breaks 20  rate 20.00  95 % interval 12.22 to 30.89\n"
            + "\n"
            + "fewer breaks recorded per 100 AI edits for opus than for sonnet (intervals do not overlap)\n"
            + Basis
            + "\n"
            + NoRanking,
            stdout);
        Assert.Equal((0, ""), (exitCode, stderr));
    }

    [Fact]
    public async Task FR26_Json_FromTheDatabase_HasTheSameNumbers()
    {
        await SeedAcceptanceAsync();

        var (exitCode, stdout, stderr) = await ScorecardAsync(null, ProfilesFormat.Json);

        Assert.Equal((0, ""), (exitCode, stderr));
        using var json = JsonDocument.Parse(stdout);
        var root = json.RootElement;
        Assert.Equal((1, 30), (root.GetProperty("version").GetInt32(), root.GetProperty("window_days").GetInt32()));
        Assert.Equal([("haiku", 49, 1), ("opus", 150, 3), ("sonnet", 100, 20)], Rows(root));
        var rule = Assert.Single(root.GetProperty("rules").EnumerateArray());
        Assert.Equal("no-db", rule.GetProperty("rule_id").GetString());
        Assert.Equal([("haiku", 49, 0), ("opus", 100, 2), ("sonnet", 100, 20)], Rows(rule));
        Assert.Equal("first_has_fewer_recorded_breaks", Assert.Single(root.GetProperty("comparisons").EnumerateArray()).GetProperty("result").GetString());
    }

    // The review's example (T5.6-b1): 60 clean live edits each, and a 200-day-old imported sonnet edit that wrote 40 lines
    // the rule matches. `check --all` records those lines today, under sonnet; they say nothing about the live edits.
    [Fact]
    public async Task FR26_OldImportedCode_FoundByCheckAll_IsNoBreak_AndGivesNoComparisonClaim()
    {
        WriteRule();
        var now = DateTimeOffset.UtcNow;
        await AddEditsAsync("opus", 60, now.AddHours(-1));
        await AddEditsAsync("sonnet", 60, now.AddHours(-1));
        var old = string.Concat(Enumerable.Range(0, 40).Select(i => string.Create(CultureInfo.InvariantCulture, $"db.query({i});\n")));
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        File.WriteAllText(Path.Combine(repository.Root, "src", "old.ts"), old);
        Assert.True((await new SqliteAiEditStore(repository.Connections).AddAsync(
            new NewAiEdit(
                CaptureRepository.SessionId, 9_999, 0, redactor.Redact("sonnet"), redactor.Redact("src/old.ts"), null, redactor.Redact(old),
                now.AddDays(-200), AiEditSource.History),
            Token)).Value);

        Assert.Equal(0, Cli("check", "--all").ExitCode);
        Assert.Equal(40L, await repository.ScalarAsync("SELECT COUNT(*) FROM violations WHERE source = 'check' AND model = 'sonnet' AND mode = 'warn';"));
        var (exitCode, stdout, _) = Cli("profiles", "--scorecard");

        Assert.Equal(0, exitCode);
        Assert.Contains("\n  sonnet  edits 60  breaks 0  rate 0.00  ", stdout, StringComparison.Ordinal);
        Assert.Contains("\ndifference between opus and sonnet is not clear\n", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("fewer breaks", stdout, StringComparison.Ordinal);
    }

    // T5.6-b2: the mode in force counts, so a local demotion takes the row away as the rule file's own mode does. The
    // rule's past breaks stay in the total.
    [Theory]
    [InlineData("off", null, false)]
    [InlineData("shadow", null, false)]
    [InlineData("warn", RuleMode.Shadow, false)]
    [InlineData("block", RuleMode.Warn, true)]
    [InlineData("shadow", RuleMode.Warn, false)]
    public async Task FR26_ARuleWhoseModeInForceIsOffOrShadow_HasNoRow_ItsBreaksStayInTheTotal(string mode, RuleMode? demotedTo, bool hasRow)
    {
        WriteRule(mode);
        await AddEditsAsync("opus", 60, Now.AddDays(-1));
        await RecordAsync("opus", "no-db", Now.AddDays(-1));
        if (demotedTo is { } demoted)
        {
            Assert.True((await new SqliteRuleHealthStore(repository.Connections).DemoteAsync(
                new RuleLocalDemotion("no-db", demoted, 0.5, 10, Now), Token)).Value);
        }

        var (exitCode, stdout, stderr) = await ScorecardAsync(null, ProfilesFormat.Text);

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains("all rules\n  opus  edits 60  breaks 1  rate 1.67  ", stdout, StringComparison.Ordinal);
        Assert.Equal(hasRow, stdout.Contains("rule no-db", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR26_OverlappingIntervals_AreNotClear()
    {
        WriteRule();
        await AddEditsAsync("opus", 60, Now.AddDays(-1));
        await AddEditsAsync("sonnet", 60, Now.AddDays(-1));
        await RecordAsync("opus", "no-db", Now.AddDays(-1));

        var (_, stdout, _) = await ScorecardAsync(null, ProfilesFormat.Text);

        Assert.Contains("\ndifference between opus and sonnet is not clear\n", stdout, StringComparison.Ordinal);
    }

    // The review's C1 cases (T5.6-c1): equal rates under the rule, so neither the edits from before its approval nor those
    // to the documentation may make a claim, in the text or the JSON.
    [Theory]
    [InlineData(-10, "src/a.ts")]
    [InlineData(-1, "docs/guide.md")]
    public async Task FR26_EditsNoRuleCovered_GiveNoComparisonClaim(int days, string file)
    {
        WriteRule();
        await AddEditsAsync("opus", 400, Now.AddDays(days), file: file);
        await AddEditsAsync("opus", 50, Now.AddDays(-1));
        await AddEditsAsync("sonnet", 100, Now.AddDays(-1));
        for (var i = 0; i < 15; i++)
        {
            await RecordAsync(i < 5 ? "opus" : "sonnet", "no-db", Now.AddDays(-1));
        }

        var (_, text, _) = await ScorecardAsync(null, ProfilesFormat.Text);
        var (_, json, _) = await ScorecardAsync(null, ProfilesFormat.Json);

        Assert.Contains("  opus  edits 450  breaks 5  rate 1.11  95 % interval 0.36 to 2.59\n", text, StringComparison.Ordinal);
        Assert.Contains("\ndifference between opus and sonnet is not clear\n" + Basis, text, StringComparison.Ordinal);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal("not_clear", Assert.Single(parsed.RootElement.GetProperty("comparisons").EnumerateArray()).GetProperty("result").GetString());
    }

    // T5.6-a8: a notice on stderr, escaped, and the rest is reported; its breaks stay in the total.
    [Fact]
    public async Task FR26_ARuleFileThatDoesNotLoad_IsANoticeOnStderr_AndTheRestIsReported()
    {
        await SeedAcceptanceAsync();
        File.WriteAllText(RulePath("broken"), "not: [a rule");

        foreach (var format in new[] { ProfilesFormat.Text, ProfilesFormat.Json })
        {
            var (exitCode, stdout, stderr) = await ScorecardAsync(null, format);

            Assert.Equal(0, exitCode);
            Assert.StartsWith("tenet: rule file not loaded: ", stderr, StringComparison.Ordinal);
            Assert.Contains("broken.yml", stderr, StringComparison.Ordinal);
            Assert.Equal(1, stderr.Count(character => character == '\n'));
            Assert.Contains("no-db", stdout, StringComparison.Ordinal);
            Assert.DoesNotContain("not loaded", stdout, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FR26_NoDatabaseYet_IsNoData_AndNoDatabaseIsCreated()
    {
        Assert.Equal((0, "tenet: no scorecard data.\n", ""), await ScorecardAsync(null, ProfilesFormat.Text));
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // T5.6-a7, through the command line: the wiring, and --model refused whatever its value.
    [Fact]
    public void FR26_TheOption_RunsThroughTheCommandLine_AndRefusesAModel()
    {
        Assert.Equal((0, "tenet: no scorecard data.\n", ""), Cli("profiles", "--scorecard"));
        Assert.Equal(0, Cli("profiles", "--scorecard", "--format", "json").ExitCode);
        foreach (var model in new[] { "opus", "unknown", "" })
        {
            Assert.Equal((2, "", "tenet profiles: --model cannot be used with --scorecard.\n"), Cli("profiles", "--scorecard", "--model", model));
        }
    }

    [Fact]
    public async Task FR26_AnInvalidConfig_IsExitTwo()
    {
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 1\nrules:\n  health_window_days: 0\n");

        var (exitCode, stdout, stderr) = await ScorecardAsync(null, ProfilesFormat.Text);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet profiles: ", stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ErrorCode.DatabaseNewerThanTenet, 2)]
    [InlineData(ErrorCode.DatabaseBusy, 1)]
    public async Task FR26_ADatabaseThatCannotBeOpened_IsExitTwoForSetup_OtherwiseOne(ErrorCode code, int expected) =>
        Assert.Equal(
            (expected, "", "tenet profiles: no \\x1B[2J\n"),
            await RunAsync(null, ProfilesFormat.Text, (_, _) => Task.FromResult(Result<ModelScorecardService>.Failure(new Error(code, "no \u001b[2J")))));

    private static List<(string?, int, int)> Rows(JsonElement parent) =>
    [
        .. parent.GetProperty("models").EnumerateArray()
            .Select(row => (row.GetProperty("model").GetString(), row.GetProperty("edits").GetInt32(), row.GetProperty("breaks").GetInt32())),
    ];

    private async Task SeedAcceptanceAsync()
    {
        WriteRule();
        await AddEditsAsync("opus", 100, Approved);
        await AddEditsAsync("opus", 50, Approved.AddTicks(-1));
        await AddEditsAsync("opus", 500, Now.AddDays(-1), AiEditSource.History);
        await AddEditsAsync("sonnet", 100, Now.AddDays(-2));
        await AddEditsAsync("haiku", 49, Now.AddDays(-2));
        var twice = new string('a', 64);
        await RecordAsync("opus", "no-db", Now.AddDays(-2), contentHash: twice, source: ViolationSource.Hook);
        await RecordAsync("opus", "no-db", Now.AddDays(-1), contentHash: twice, source: ViolationSource.Check);
        await RecordAsync("opus", "no-db", Now.AddDays(-1), source: ViolationSource.Check);
        await RecordAsync("opus", "no-db", Now.AddDays(-1), source: ViolationSource.PreCommit);
        await RecordAsync("opus", "no-db", Approved);
        await RecordAsync("opus", "no-db", Approved.AddTicks(-1));
        await RecordAsync("opus", "no-db", Now.AddDays(-1), ViolationStatus.Wrong);
        for (var i = 0; i < 20; i++)
        {
            await RecordAsync("sonnet", "no-db", Now.AddDays(-2));
        }

        await RecordAsync("haiku", "deleted-rule", Now.AddDays(-2));
    }

    private string RulePath(string id) => Path.Combine(repository.Root, ".tenet", "rules", id + ".yml");

    private void WriteRule(string mode = "warn")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RulePath("no-db"))!);
        File.WriteAllText(RulePath("no-db"), $"""
            id: no-db
            summary: No database calls in src.
            rationale: Queries go through the store.
            mode: {mode}
            learned_from:
              - kind: words
                by: you
            backtest:
              past_catches: 0
              current_hits: 0
            approved_by: you
            approved_at: 2026-12-10
            check:
              engine: ast-grep
              language: typescript
              files: ["src/**"]
              rule:
                pattern: db.query($$$)
            message: Use the store.

            """);
    }

    private Task<(int ExitCode, string Stdout, string Stderr)> ScorecardAsync(string? model, ProfilesFormat format) =>
        RunAsync(model, format, (root, cancellationToken) => CompositionRoot.OpenScorecardAsync(root, new FixedClock(Now), cancellationToken));

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string? model, ProfilesFormat format, Func<string, CancellationToken, Task<Result<ModelScorecardService>>> open)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var handler = new ProfilesHandler(stdout, stderr, () => repository.Root, (_, _) => throw new InvalidOperationException("no profiles"), open);
        var exitCode = await handler.RunScorecardAsync(model, format, Token);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private (int ExitCode, string Stdout, string Stderr) Cli(params string[] arguments)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            AstGrep = DoctorRun.PinnedAstGrep,
        };
        var exitCode = CompositionRoot.Run(arguments, environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private async Task MigrateAsync() =>
        Assert.True((await new MigrationRunner(repository.Connections, new FixedClock(Now), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);

    private async Task AddEditsAsync(string model, int count, DateTimeOffset at, AiEditSource source = AiEditSource.Live, string file = "src/a.ts")
    {
        await MigrateAsync();
        await using var connection = await repository.Connections.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT OR IGNORE INTO sessions (id, tool, model, started_at) VALUES ($session, 'claude-code', 'm', '2026-01-01T00:00:00.0000000+00:00');
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < $count)
            INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts, source)
            SELECT $session, $line, i, $model, $file, 'x', $ts, $source FROM n;
            """;
        command.Parameters.AddWithValue("$session", CaptureRepository.SessionId);
        command.Parameters.AddWithValue("$line", ++line);
        command.Parameters.AddWithValue("$count", count);
        command.Parameters.AddWithValue("$model", model);
        command.Parameters.AddWithValue("$file", file);
        command.Parameters.AddWithValue("$ts", at.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$source", source == AiEditSource.Live ? "live" : "history");
        await command.ExecuteNonQueryAsync(Token);
    }

    private async Task RecordAsync(
        string model, string ruleId, DateTimeOffset at, ViolationStatus status = ViolationStatus.Open, string? contentHash = null,
        ViolationSource source = ViolationSource.Hook)
    {
        await MigrateAsync();
        var store = new SqliteViolationStore(repository.Connections);
        line++;
        var recorded = await store.RecordAsync(
            [
                new NewViolation(
                    ruleId,
                    RuleMode.Warn,
                    redactor.Redact(model),
                    null,
                    source,
                    null,
                    redactor.Redact("src/a.ts"),
                    line,
                    contentHash ?? line.ToString("x64", CultureInfo.InvariantCulture),
                    0,
                    at,
                    ViolationStatus.Open,
                    null),
            ],
            Token);
        Assert.True(recorded.IsSuccess, recorded.IsSuccess ? null : recorded.Error.Message);
        if (status != ViolationStatus.Open)
        {
            Assert.True((await store.TransitionAsync([recorded.Value[0].Id], status, null, Token)).Value);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}

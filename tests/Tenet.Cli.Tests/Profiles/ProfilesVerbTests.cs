using System.Globalization;
using System.Text.Json;
using Tenet.Cli.Profiles;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Learn;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Profiles.Attribution;
using Tenet.Profiles.Reports;

namespace Tenet.Cli.Tests.Profiles;

/// <summary>
/// <c>tenet profiles [--model &lt;name&gt;] [--format text|json]</c> (SPEC.md §2, §4, §7.9 Details; FR-13; DECISIONS W4-f
/// T5.2-3, T5.2-4, T5.2-5 … T5.2-12) on a real repository and database, with a fixed clock (R-TEST-4): the text and JSON
/// version 1 output, no data, the model filter, and one test per exit code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProfilesVerbTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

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

    // T5.2-4, T5.2-5, T5.2-6, T5.2-7: the header with the window, then one block per model in ordinal order, its rows
    // indented by 2 spaces in ordinal order of rule id, the day of last seen in UTC, one blank line between blocks.
    [Fact]
    public async Task FR13_Text_IsTheHeader_ThenOneBlockPerModel()
    {
        await RecordAsync("sonnet", "no-console", Now.AddDays(-2));
        await RecordAsync("opus", "no-db", Now.AddDays(-8));
        await RecordAsync("opus", "no-console", Now.AddDays(-3));
        await RecordAsync("opus", "no-console", new DateTimeOffset(2026, 12, 17, 23, 30, 0, TimeSpan.FromHours(-5)), ViolationStatus.Fixed);

        var (exitCode, stdout, stderr) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal(
            (0,
                "tenet: model profiles over the last 30 days.\n"
                + "opus\n"
                + "  no-console  breaks 2  fixes 1  last 2026-12-18\n"
                + "  no-db  breaks 1  fixes 0  last 2026-12-10\n"
                + "\n"
                + "sonnet\n"
                + "  no-console  breaks 1  fixes 0  last 2026-12-16\n",
                ""),
            (exitCode, stdout, stderr));
    }

    // T5.2-3: the window is the repo config's rules.health_window_days, printed in the header.
    [Fact]
    public async Task FR13_TheWindow_IsRulesHealthWindowDays()
    {
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 1\nrules:\n  health_window_days: 7\n");
        await RecordAsync("opus", "no-console", Now.AddDays(-6));
        await RecordAsync("opus", "no-db", Now.AddDays(-8));

        var (exitCode, stdout, _) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal(
            (0, "tenet: model profiles over the last 7 days.\nopus\n  no-console  breaks 1  fixes 0  last 2026-12-12\n"),
            (exitCode, stdout));
    }

    // T5.2-4: model names and rule ids come from the database, so they are escaped as in doctor (§7.14).
    [Fact]
    public async Task FR13_Text_EscapesTheModelName()
    {
        await RecordAsync("evil\u001b[2J\u202e", "no-console", Now.AddDays(-1));

        var (_, stdout, _) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Contains("\nevil\\x1B[2J\\u{202E}\n", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', stdout);
    }

    // T5.2-4: the store checks a rule id's format when it writes, but the profile reads whatever the database holds, so a
    // rule id put there by another writer is escaped too.
    [Fact]
    public async Task FR13_Text_EscapesTheRuleId()
    {
        await MigrateAsync();
        await using (var connection = await repository.Connections.OpenAsync(Token))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                INSERT INTO violations (rule_id, mode, model, source, file, line, content_hash, occurrence, ts, status)
                VALUES ($rule_id, 'warn', 'opus', 'check', 'src/a.ts', 1, $hash, 0, $ts, 'open');
                """;
            command.Parameters.AddWithValue("$rule_id", "no-db\u001b[2J\u202e");
            command.Parameters.AddWithValue("$hash", new string('a', 64));
            command.Parameters.AddWithValue("$ts", Now.AddDays(-1).ToString("O", CultureInfo.InvariantCulture));
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Token));
        }

        var (_, stdout, _) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Contains("\n  no-db\\x1B[2J\\u{202E}  breaks 1  fixes 0  last ", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', stdout);
        Assert.DoesNotContain('\u202e', stdout);
    }

    // T5.2-4, T5.2-6: JSON version 1, last_seen as the full ISO 8601 UTC time in the "O" format the database stores (§5.7).
    [Fact]
    public async Task FR13_Json_IsVersion1()
    {
        await RecordAsync("opus", "no-console", new DateTimeOffset(2026, 12, 17, 23, 30, 0, TimeSpan.FromHours(-5)), ViolationStatus.Fixed);
        await RecordAsync("sonnet", "no-db", Now.AddDays(-2));

        var (exitCode, stdout, stderr) = await ProfilesAsync(null, ProfilesFormat.Json);

        Assert.Equal((0, ""), (exitCode, stderr));
        using var json = JsonDocument.Parse(stdout);
        var root = json.RootElement;
        Assert.Equal(["version", "window_days", "models"], root.EnumerateObject().Select(member => member.Name));
        Assert.Equal((1, 30), (root.GetProperty("version").GetInt32(), root.GetProperty("window_days").GetInt32()));
        var models = root.GetProperty("models").EnumerateArray().ToList();
        Assert.Equal(["opus", "sonnet"], models.Select(model => model.GetProperty("model").GetString()));
        Assert.Equal(["model", "rules"], models[0].EnumerateObject().Select(member => member.Name));
        var rule = Assert.Single(models[0].GetProperty("rules").EnumerateArray());
        Assert.Equal(["rule_id", "breaks", "fixes", "last_seen"], rule.EnumerateObject().Select(member => member.Name));
        Assert.Equal(
            ("no-console", 1, 1, "2026-12-18T04:30:00.0000000+00:00"),
            (rule.GetProperty("rule_id").GetString(), rule.GetProperty("breaks").GetInt32(), rule.GetProperty("fixes").GetInt32(),
                rule.GetProperty("last_seen").GetString()));
    }

    // T5.2-4: no data, and no database yet is no data; the database is not created.
    [Fact]
    public async Task FR13_NoDatabaseYet_IsNoData_AndNoDatabaseIsCreated()
    {
        var (exitCode, stdout, stderr) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal((0, "tenet: no profile data.\n", ""), (exitCode, stdout, stderr));
        Assert.False(File.Exists(repository.DatabasePath));
    }

    [Fact]
    public async Task FR13_OnlyUnknownOrFalseAlarmViolations_IsNoData()
    {
        await RecordAsync(ModelName.Unknown, "no-console", Now.AddDays(-1));
        await RecordAsync("opus", "no-db", Now.AddDays(-1), ViolationStatus.Wrong);

        Assert.Equal((0, "tenet: no profile data.\n", ""), await ProfilesAsync(null, ProfilesFormat.Text));
    }

    // T5.2-10: a script always gets valid JSON version 1.
    [Fact]
    public async Task FR13_Json_WithNoData_HasAnEmptyModelsList()
    {
        var (exitCode, stdout, _) = await ProfilesAsync(null, ProfilesFormat.Json);

        Assert.Equal(0, exitCode);
        using var json = JsonDocument.Parse(stdout);
        Assert.Equal((1, 30, 0), (json.RootElement.GetProperty("version").GetInt32(), json.RootElement.GetProperty("window_days").GetInt32(),
            json.RootElement.GetProperty("models").GetArrayLength()));
    }

    // T5.2-4: --model is an exact, ordinal match.
    [Fact]
    public async Task FR13_AModel_ShowsOnlyThatModelsBlock()
    {
        await RecordAsync("opus", "no-console", Now.AddDays(-1));
        await RecordAsync("Opus", "no-db", Now.AddDays(-1));

        var (exitCode, stdout, _) = await ProfilesAsync("opus", ProfilesFormat.Text);

        Assert.Equal((0, "tenet: model profiles over the last 30 days.\nopus\n  no-console  breaks 1  fixes 0  last 2026-12-17\n"), (exitCode, stdout));
    }

    // T5.2-9: the filter shows, and the name is escaped.
    [Fact]
    public async Task FR13_AModelWithNoData_SaysSoForThatModel_AndExitsZero()
    {
        await RecordAsync("opus", "no-console", Now.AddDays(-1));

        Assert.Equal((0, "tenet: no profile data for model OPUS\\x1B[2J.\n", ""), await ProfilesAsync("OPUS\u001b[2J", ProfilesFormat.Text));
    }

    [Fact]
    public async Task FR13_AModelWithNoData_InJson_HasAnEmptyModelsList()
    {
        await RecordAsync("opus", "no-console", Now.AddDays(-1));

        var (exitCode, stdout, _) = await ProfilesAsync("sonnet", ProfilesFormat.Json);

        Assert.Equal(0, exitCode);
        using var json = JsonDocument.Parse(stdout);
        Assert.Equal(0, json.RootElement.GetProperty("models").GetArrayLength());
    }

    // T5.2-4, T5.2-9: unknown is never profiled, and an empty or blank name is a usage error.
    [Theory]
    [InlineData("unknown")]
    [InlineData("")]
    [InlineData("  ")]
    public async Task FR13_TheModelUnknownOrABlankModel_IsExitTwo(string model)
    {
        var (exitCode, stdout, stderr) = await ProfilesAsync(model, ProfilesFormat.Text);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet profiles: ", stderr, StringComparison.Ordinal);
    }

    // T5.2-8: the profile is history: a rule whose file no longer loads, or that has none, is still shown.
    [Fact]
    public async Task FR13_ARuleWithoutALoadingRuleFile_IsStillShown()
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "rules"));
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "rules", "no-console.yml"), "not: [a rule");
        await RecordAsync("opus", "no-console", Now.AddDays(-1));
        await RecordAsync("opus", "deleted-rule", Now.AddDays(-1));

        var (exitCode, stdout, _) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal(0, exitCode);
        Assert.Contains("  deleted-rule  breaks 1", stdout, StringComparison.Ordinal);
        Assert.Contains("  no-console  breaks 1", stdout, StringComparison.Ordinal);
    }

    // SPEC.md §10 FR-13: pre-commit violations whose line no AI edit wrote are `unknown` and absent from profiles.
    // The pre-commit hook comes with T4.6, so this records the violations as it will: attributed by T5.1's line match.
    [Fact]
    public async Task FR13_UnmatchedPreCommitViolations_AreUnknown_AndAbsentFromProfiles()
    {
        await MigrateAsync();
        Assert.True((await new SqliteSessionStore(repository.Connections).AddAsync(
            new NewSession(CaptureRepository.SessionId, AiTool.ClaudeCode, redactor.Redact("opus"), null, Now.AddDays(-2)), Token)).IsSuccess);
        Assert.True((await new SqliteAiEditStore(repository.Connections).AddAsync(
            new NewAiEdit(CaptureRepository.SessionId, 0, 0, redactor.Redact("opus"), redactor.Redact("src/a.ts"), null,
                redactor.Redact("const a = 1;\nconsole.log(a);\n"), Now.AddDays(-2), AiEditSource.Live),
            Token)).Value);
        var attributor = new AiEditLineAttributor(new SqliteAiEditStore(repository.Connections));
        var matched = await attributor.AttributeAsync(new ModelAttributionInput(redactor.Redact("src/a.ts"), redactor.Redact("  console.log(a);"), null), Token);
        var unmatched = await attributor.AttributeAsync(new ModelAttributionInput(redactor.Redact("src/a.ts"), redactor.Redact("console.log(b);"), null), Token);
        Assert.Equal(("opus", ModelName.Unknown), (matched.Value, unmatched.Value));
        await RecordAsync(matched.Value, "no-console", Now.AddDays(-1), source: ViolationSource.PreCommit);
        await RecordAsync(unmatched.Value, "no-console", Now.AddDays(-1), source: ViolationSource.PreCommit);
        await RecordAsync(unmatched.Value, "no-db", Now.AddDays(-1), source: ViolationSource.PreCommit);

        var (exitCode, stdout, _) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal(
            (0, "tenet: model profiles over the last 30 days.\nopus\n  no-console  breaks 1  fixes 0  last 2026-12-17\n"),
            (exitCode, stdout));
        Assert.Equal(2L, await repository.ScalarAsync("SELECT COUNT(*) FROM violations WHERE model = 'unknown' AND source = 'pre-commit';"));
    }

    // Exit 2 for no .tenet/ (T5.2-4): a repository without one, and a folder outside any repository.
    [Fact]
    public async Task FR13_NoTenetFolder_IsExitTwo()
    {
        using var bare = CaptureRepository.Create(config: null);
        var outside = Directory.CreateTempSubdirectory("tenet-tests-outside-").FullName;
        try
        {
            foreach (var folder in new[] { bare.Root, outside })
            {
                var (exitCode, stdout, stderr) = await ProfilesAsync(null, ProfilesFormat.Text, folder);
                Assert.Equal((2, ""), (exitCode, stdout));
                Assert.Contains(".tenet", stderr, StringComparison.Ordinal);
            }
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task FR13_AnInvalidConfig_IsExitTwo()
    {
        File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 1\nrules:\n  health_window_days: 0\n");

        var (exitCode, stdout, stderr) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet profiles: ", stderr, StringComparison.Ordinal);
    }

    // T5.2-11: a database git tracks is a setup refusal, exit 2.
    [Fact]
    public async Task FR13_ATrackedDatabase_IsExitTwo()
    {
        await RecordAsync("opus", "no-console", Now.AddDays(-1));
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, stdout, stderr) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.Contains("tracked by git", stderr, StringComparison.Ordinal);
    }

    // T5.2-11: a database file that is a link is a setup refusal, exit 2.
    [Fact]
    public async Task FR13_ALinkedDatabase_IsExitTwo()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(repository.DatabasePath)!);
        var outside = Path.Combine(configFolder, "outside.db");
        File.WriteAllText(outside, "");
        DatabaseLinks.CreateOrSkip(repository.DatabasePath, outside);

        var (exitCode, _, stderr) = await ProfilesAsync(null, ProfilesFormat.Text);

        Assert.Equal(2, exitCode);
        Assert.Contains("link", stderr, StringComparison.Ordinal);
    }

    // T5.2-11: a setup refusal is exit 2; a busy database or another database failure is exit 1. The text is escaped.
    [Theory]
    [InlineData(ErrorCode.DatabaseNewerThanTenet, 2)]
    [InlineData(ErrorCode.ConfigInvalid, 2)]
    [InlineData(ErrorCode.DatabaseBusy, 1)]
    [InlineData(ErrorCode.DatabaseInvalid, 1)]
    [InlineData(ErrorCode.GitFailed, 1)]
    public async Task FR13_ADatabaseThatCannotBeOpened_IsExitTwoForSetup_OtherwiseOne(ErrorCode code, int expected)
    {
        var (exitCode, stdout, stderr) = await RunAsync(
            null, ProfilesFormat.Text, (_, _) => Task.FromResult(Result<ModelProfileService>.Failure(new Error(code, "no \u001b[2J"))));

        Assert.Equal((expected, "", "tenet profiles: no \\x1B[2J\n"), (exitCode, stdout, stderr));
    }

    // T5.2-11: a busy database while reading the profile is exit 1.
    [Fact]
    public async Task FR13_ABusyDatabaseWhileReading_IsExitOne()
    {
        var service = new ModelProfileService(new BusyProfiles(), new FixedClock(Now), 30);

        var (exitCode, stdout, stderr) = await RunAsync(null, ProfilesFormat.Json, (_, _) => Task.FromResult(Result<ModelProfileService>.Success(service)));

        Assert.Equal((1, "", "tenet profiles: locked\n"), (exitCode, stdout, stderr));
    }

    // Through the command line (SPEC.md §2, §4): the wiring, and the parser's usage errors.
    [Fact]
    public void FR13_TheVerb_RunsThroughTheCommandLine()
    {
        Assert.Equal((0, "tenet: no profile data.\n", ""), Cli("profiles"));
        Assert.Equal((0, "tenet: no profile data for model opus.\n", ""), Cli("profiles", "--model", "opus", "--format", "text"));
        Assert.Equal(0, Cli("profiles", "--format", "json").ExitCode);
    }

    // T5.2-12: --scorecard comes with T5.6; until then the parser refuses it.
    [Theory]
    [InlineData("--scorecard")]
    [InlineData("--format", "yaml")]
    [InlineData("--model")]
    public void FR13_AnUnknownOptionOrValue_IsExitTwo(params string[] arguments) =>
        Assert.Equal(2, Cli(["profiles", .. arguments]).ExitCode);

    private Task<(int ExitCode, string Stdout, string Stderr)> ProfilesAsync(string? model, ProfilesFormat format, string? workingDirectory = null) =>
        RunAsync(model, format, (root, cancellationToken) => CompositionRoot.OpenProfilesAsync(root, new FixedClock(Now), cancellationToken), workingDirectory);

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string? model,
        ProfilesFormat format,
        Func<string, CancellationToken, Task<Result<ModelProfileService>>> open,
        string? workingDirectory = null)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var exitCode = await new ProfilesHandler(stdout, stderr, () => workingDirectory ?? repository.Root, open).RunAsync(model, format, Token);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private (int ExitCode, string Stdout, string Stderr) Cli(params string[] arguments)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(arguments, environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private async Task MigrateAsync() =>
        Assert.True((await new MigrationRunner(repository.Connections, new FixedClock(Now), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);

    private async Task RecordAsync(
        string model, string ruleId, DateTimeOffset at, ViolationStatus status = ViolationStatus.Open, ViolationSource source = ViolationSource.Check)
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
                    line.ToString("x64", CultureInfo.InvariantCulture),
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

    private sealed class BusyProfiles : IModelProfileStore
    {
        public Task<Result<IReadOnlyList<ModelRuleProfile>>> ListAsync(DateTimeOffset now, int windowDays, CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<ModelRuleProfile>>.Failure(new Error(ErrorCode.DatabaseBusy, "locked")));
    }
}

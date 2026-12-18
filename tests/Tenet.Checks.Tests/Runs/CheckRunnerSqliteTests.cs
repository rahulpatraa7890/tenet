using System.Text.Json;
using Tenet.Checks.HitFilters;
using Tenet.Checks.Runs;
using Tenet.Checks.Tests.HitFilters;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Checks.Tests.Runs;

// SPEC.md §7.8 steps 4, 6 and 7 against the real violations table (S-5: real SQLite in a temp folder): a suppressed hit,
// then the same hit with its comment removed, then the hit gone, move one row suppressed → open → fixed, and the move
// back to open clears the suppression's reason (DECISIONS W4-f T4.3-3, T4.3-8).
[Trait("Category", "Integration")]
public sealed class CheckRunnerSqliteTests : IAsyncLifetime
{
    private const string Session = "5b1f0c1e-0000-4000-8000-000000000001";
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-runner-sqlite-repo");

    private readonly ScratchFolder folder = new();
    private readonly FakeEngine engine = new();
    private readonly FakeFiles files = new();
    private readonly IRedactor redactor = Redactor.Create([]).Value;
    private SqliteViolationStore store = null!;
    private CheckRunner runner = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var connections = new SqliteConnectionFactory(Path.Combine(folder.Root, "tenet.db"));
        var migrated = await new MigrationRunner(connections, new FixedClock(Now), TenetMigrations.CreateReader().Read()).MigrateAsync(Token);
        Assert.True(migrated.IsSuccess);
        store = new SqliteViolationStore(connections);
        runner = new CheckRunner(
            engine,
            new HitFilterChain([new ChangedLinesFilter(), new SuppressionFilter(files, redactor)]),
            store,
            new SqliteRuleHealthStore(connections),
            new FakeAttributor(),
            files,
            redactor,
            new FixedClock(Now),
            new RecordingLogger());
    }

    public ValueTask DisposeAsync()
    {
        folder.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR12_ASuppressedRow_IsReopenedWithoutItsReason_ThenFixed()
    {
        engine.Hits.Add(new Hit("no-db", "src/a.ts", 2));
        Write("// tenet-ignore: no-db legacy import\ndb.query()\n");
        var suppressed = await RunAsync();

        Write("ok()\ndb.query()\n");
        var reopened = await RunAsync();
        var id = Assert.Single(reopened.Reported).Item.ViolationId;
        var open = (await store.GetAsync(id, Token)).Value!;

        engine.Hits.Clear();
        Write("ok()\nrepo.query()\n");
        await RunAsync();
        var fixedRow = (await store.GetAsync(id, Token)).Value!;

        Assert.Empty(suppressed.Reported);
        Assert.Equal((ViolationStatus.Open, (string?)null), (open.Status, open.Reason));
        Assert.Equal(ViolationStatus.Fixed, fixedRow.Status);
        Assert.Null((await store.GetAsync(id + 1, Token)).Value);
    }

    private async Task<CheckRunResult> RunAsync()
    {
        using var rule = JsonDocument.Parse("""{"pattern": "db.query()"}""");
        var request = new CheckRunRequest(
            Root,
            [
                new RuleFile(
                    "no-db", "s", "r", RuleMode.Block, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 15),
                    new RuleCheck("no-db", "typescript", ["src/**/*.ts"], rule.RootElement.Clone()), null, "Use a repository."),
            ],
            ["src/a.ts"],
            null,
            ViolationSource.Hook,
            Session,
            AiTool.ClaudeCode,
            "claude-opus",
            false);
        var result = await runner.RunAsync(request, Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    private void Write(string text) => files.Texts[Path.Combine(Root, "src", "a.ts")] = text;
}

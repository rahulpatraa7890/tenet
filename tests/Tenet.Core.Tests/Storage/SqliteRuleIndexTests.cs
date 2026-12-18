using System.Text.Json;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// IRuleIndex (SPEC.md §6; ARCHITECTURE.md §5; DECISIONS P3-1 k): the `rules` table, rebuilt from the rule files that load.
public sealed class SqliteRuleIndexTests : IAsyncLifetime
{
    private StoreDatabase database = null!;
    private SqliteRuleIndex index = null!;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.CreateAsync();
        index = new SqliteRuleIndex(database.Connections);
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR19_ReplaceAll_ThenList_ReturnsTheIndexedRules()
    {
        var rule = RuleFileSample("db-via-repository", [new SilentGitOrigin(["a1b2c3d"]), new ChatOrigin("0f3c2a9e-7b41"), new SilentGitOrigin(["e4f5a6b"])]);

        var replaced = await index.ReplaceAllAsync([NewRuleIndexEntry.From(rule, database.Redactor)], Token);
        var listed = await index.ListAsync(Token);

        Assert.True(replaced.IsSuccess);
        var indexed = Assert.Single(listed.Value);
        Assert.Equal(
            new Rule("db-via-repository", "Route files must not call the database.", ".tenet/rules/db-via-repository.yml", "silent_git,chat", "you", new DateOnly(2026, 11, 25), RuleMode.Warn),
            indexed);
    }

    [Fact]
    public async Task ReplaceAll_RemovesRulesNoLongerGiven()
    {
        await index.ReplaceAllAsync([NewRuleIndexEntry.From(RuleFileSample("a", [new WordsOrigin("you")]), database.Redactor)], Token);

        await index.ReplaceAllAsync([NewRuleIndexEntry.From(RuleFileSample("b", [new ImportedOrigin("pack", "a")]), database.Redactor)], Token);

        var indexed = Assert.Single((await index.ListAsync(Token)).Value);
        Assert.Equal(("b", "imported"), (indexed.Id, indexed.CreatedFrom));
    }

    [Fact]
    public async Task ReplaceAll_WithNothing_EmptiesTheIndex()
    {
        await index.ReplaceAllAsync([NewRuleIndexEntry.From(RuleFileSample("a", [new WordsOrigin("you")]), database.Redactor)], Token);

        Assert.True((await index.ReplaceAllAsync([], Token)).IsSuccess);

        Assert.Empty((await index.ListAsync(Token)).Value);
    }

    // R-SEC-1: the summary and the approver are stored redacted.
    [Fact]
    public async Task FR15_TheSummary_IsStoredRedacted()
    {
        var rule = RuleFileSample("a", [new WordsOrigin("you")]) with { Summary = "Never use password=hunter2secret here." };

        await index.ReplaceAllAsync([NewRuleIndexEntry.From(rule, database.Redactor)], Token);

        var stored = (string)(await database.ScalarAsync("SELECT summary FROM rules;"))!;
        Assert.DoesNotContain("hunter2secret", stored, StringComparison.Ordinal);
    }

    // SPEC.md §6: the plain keys are checked by format, never echoed; an id of only digits is not a rule id (G3-b).
    [Theory]
    [InlineData("../x")]
    [InlineData("2024")]
    public async Task ReplaceAll_WithAnIdThatIsNotASlug_IsRefused_AndKeepsTheIndex(string id)
    {
        await index.ReplaceAllAsync([NewRuleIndexEntry.From(RuleFileSample("a", [new WordsOrigin("you")]), database.Redactor)], Token);
        var bad = NewRuleIndexEntry.From(RuleFileSample("a", [new WordsOrigin("you")]), database.Redactor) with { Id = id };

        var result = await index.ReplaceAllAsync([bad], Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, result.Error.Code);
        Assert.DoesNotContain(id, result.Error.Message, StringComparison.Ordinal);
        Assert.Equal("a", Assert.Single((await index.ListAsync(Token)).Value).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("chat,unknown")]
    [InlineData("chat;DROP")]
    public async Task ReplaceAll_WithAnUnknownOriginKind_IsRefused(string createdFrom)
    {
        var bad = NewRuleIndexEntry.From(RuleFileSample("a", [new WordsOrigin("you")]), database.Redactor) with { CreatedFrom = createdFrom };

        var result = await index.ReplaceAllAsync([bad], Token);

        Assert.Equal(ErrorCode.KeyFormatInvalid, result.Error.Code);
    }

    [Fact]
    public async Task ApprovedAt_IsStoredAsAPlainDate()
    {
        await index.ReplaceAllAsync([NewRuleIndexEntry.From(RuleFileSample("a", [new WordsOrigin("you")]), database.Redactor)], Token);

        Assert.Equal("2026-11-25", await database.ScalarAsync("SELECT approved_at FROM rules;"));
    }

    // R-SEC-1: the input record's only plain strings are its keys, which the store checks by format.
    [Fact]
    public void FR15_TheInputRecord_HasNoPlainTextButItsKeys()
    {
        var plain = typeof(NewRuleIndexEntry).GetProperties()
            .Where(property => property.PropertyType == typeof(string))
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(["CreatedFrom", "Id"], plain);
        Assert.All(
            new[] { nameof(NewRuleIndexEntry.Summary), nameof(NewRuleIndexEntry.ApprovedBy) },
            name => Assert.Equal(typeof(Redacted<string>), typeof(NewRuleIndexEntry).GetProperty(name)!.PropertyType));
    }

    private static RuleFile RuleFileSample(string id, IReadOnlyList<RuleOrigin> learnedFrom)
    {
        using var rule = JsonDocument.Parse("""{"pattern":"db.$M($$$)"}""");
        return new RuleFile(
            id,
            "Route files must not call the database.",
            "Keeps queries in one place.",
            RuleMode.Warn,
            learnedFrom,
            new RuleBacktest(7, 0),
            "you",
            new DateOnly(2026, 11, 25),
            new RuleCheck(id, "typescript", ["src/routes/**/*.ts"], rule.RootElement.Clone()),
            null,
            "Database access belongs in src/repositories/.");
    }

    private static CancellationToken Token => StoreDatabase.Token;
}

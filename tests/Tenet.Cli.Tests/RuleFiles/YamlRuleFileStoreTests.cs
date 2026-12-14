using System.Text;
using System.Text.Json;
using Tenet.Checks.RuleFiles;
using Tenet.Cli.Init;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.RuleFiles;

// IRuleFileStore over real files with the real GuardedFiles (SPEC.md §5.3, §5.7; DECISIONS P3-1 b, c, n). The rule
// folder of a repository is untrusted (FR-19): links, oversized files and crowded folders are refused (R-TEST-11).
public sealed class YamlRuleFileStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "tenet-tests-rules-" + Guid.NewGuid().ToString("N"));

    public YamlRuleFileStoreTests() => Directory.CreateDirectory(Path.Combine(root, ".tenet"));

    private string RulesFolder => Path.Combine(root, ".tenet", "rules");

    private YamlRuleFileStore Store => new(root, new GuardedFiles());

    public void Dispose()
    {
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Where(entry => entry.LinkTarget is not null)
            .ToList())
        {
            entry.Delete();
        }

        Directory.Delete(root, recursive: true);
        if (Directory.Exists(root + "-outside"))
        {
            Directory.Delete(root + "-outside", recursive: true);
        }
    }

    [Fact]
    public async Task NoRulesFolder_LoadsNoRule()
    {
        var loaded = await Store.LoadAllAsync(Token);

        Assert.Empty(loaded.Value.Rules);
        Assert.Empty(loaded.Value.Failures);
    }

    [Fact]
    public async Task FR19_GoodFilesLoad_AndABadFileIsReportedByName()
    {
        WriteRule("a-rule", RuleText("a-rule"));
        WriteRule("b-rule", RuleText("b-rule"));
        WriteRule("bad-rule", RuleText("bad-rule").Replace("language: typescript", "language: mylang", StringComparison.Ordinal));

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Equal(["a-rule", "b-rule"], loaded.Rules.Select(rule => rule.Id).Order(StringComparer.Ordinal));
        var failure = Assert.Single(loaded.Failures);
        Assert.Equal(ErrorCode.ConfigInvalid, failure.Error.Code);
        Assert.Contains(".tenet/rules/bad-rule.yml", failure.Error.Message, StringComparison.Ordinal);
        Assert.Equal("bad-rule", failure.RuleId);
    }

    [Fact]
    public async Task OtherFilesAndTheTestsFolder_AreIgnored()
    {
        WriteRule("a-rule", RuleText("a-rule"));
        File.WriteAllText(Path.Combine(RulesFolder, "README.md"), "notes");
        File.WriteAllText(Path.Combine(RulesFolder, "a-rule.yaml"), "not a rule file name");
        Directory.CreateDirectory(Path.Combine(RulesFolder, "tests"));
        File.WriteAllText(Path.Combine(RulesFolder, "tests", "a-rule.test.yml"), "id: a-rule\n");

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Equal("a-rule", Assert.Single(loaded.Rules).Id);
        Assert.Empty(loaded.Failures);
    }

    // A file name that is not `<slug>.yml` is not echoed: it is repository text and could hold anything.
    [Theory]
    [InlineData("Bad Name.yml")]
    [InlineData("SECRETVALUE.yml")]
    [InlineData(".hidden.yml")]
    [InlineData("nul-x..yml")]
    public async Task FR19_AFileNameThatIsNotASlug_IsReported_WithoutItsName(string name)
    {
        Directory.CreateDirectory(RulesFolder);
        File.WriteAllText(Path.Combine(RulesFolder, name), RuleText("x"));

        var failure = Assert.Single((await Store.LoadAllAsync(Token)).Value.Failures);

        Assert.DoesNotContain(Path.GetFileNameWithoutExtension(name), failure.Error.Message, StringComparison.Ordinal);
        Assert.Contains(".tenet/rules", failure.Error.Message, StringComparison.Ordinal);
        Assert.Null(failure.RuleId);
    }

    // DECISIONS G3-b: an id of only digits would be read as a candidate id by `tenet backtest`, so `123.yml` with
    // `id: 123` is not loaded, and the reason says so.
    [Fact]
    public async Task FR19_ARuleFileWhoseIdIsOnlyDigits_IsNotLoaded_SayingWhy()
    {
        WriteRule("a-rule", RuleText("a-rule"));
        WriteRule("123", RuleText("123"));

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Equal("a-rule", Assert.Single(loaded.Rules).Id);
        var failure = Assert.Single(loaded.Failures);
        Assert.Equal(ErrorCode.ConfigInvalid, failure.Error.Code);
        Assert.Contains("not only digits", failure.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("123", failure.Error.Message, StringComparison.Ordinal);
        Assert.Null(failure.RuleId);
    }

    [Fact]
    public async Task FR19_AFolderNamedLikeARuleFile_IsReported()
    {
        Directory.CreateDirectory(Path.Combine(RulesFolder, "a-rule.yml"));

        var failure = Assert.Single((await Store.LoadAllAsync(Token)).Value.Failures);

        Assert.Contains(".tenet/rules/a-rule.yml", failure.Error.Message, StringComparison.Ordinal);
    }

    // R-SEC-16: 64 KiB per rule file, enforced while reading; a test just over the limit.
    [Fact]
    public async Task FR19_ARuleFileOver64KiB_IsNotLoaded()
    {
        var text = RuleText("big-rule");
        var padding = (64 * 1024) - Encoding.UTF8.GetByteCount(text);
        WriteRule("big-rule", text + "#" + new string('x', padding - 2) + "\n");
        Assert.Equal(64 * 1024, new FileInfo(Path.Combine(RulesFolder, "big-rule.yml")).Length);
        Assert.Single((await Store.LoadAllAsync(Token)).Value.Rules);

        WriteRule("big-rule", text + "#" + new string('x', padding - 1) + "\n");
        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Empty(loaded.Rules);
        Assert.Contains(".tenet/rules/big-rule.yml", Assert.Single(loaded.Failures).Error.Message, StringComparison.Ordinal);
    }

    // P3-1 (b): at most 500 rule files; more is a folder error and no rule loads.
    [Fact]
    public async Task FR19_MoreThan500RuleFiles_LoadsNoRule()
    {
        Directory.CreateDirectory(RulesFolder);
        for (var i = 0; i < 500; i++)
        {
            File.WriteAllText(Path.Combine(RulesFolder, $"r{i}.yml"), RuleText($"r{i}"));
        }

        Assert.Equal(500, (await Store.LoadAllAsync(Token)).Value.Rules.Count);

        File.WriteAllText(Path.Combine(RulesFolder, "r500.yml"), RuleText("r500"));
        var loaded = await Store.LoadAllAsync(Token);

        Assert.False(loaded.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, loaded.Error.Code);
        Assert.Contains("500", loaded.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR19_ARulesFolderThatIsALink_LoadsNoRule()
    {
        var outside = Directory.CreateDirectory(Path.Combine(root + "-outside", "rules")).FullName;
        File.WriteAllText(Path.Combine(outside, "a-rule.yml"), RuleText("a-rule"));
        TestLinks.Directory(RulesFolder, outside);

        var loaded = await Store.LoadAllAsync(Token);

        Assert.False(loaded.IsSuccess);
        Assert.Equal(ErrorCode.PathIsLink, loaded.Error.Code);
    }

    [Fact]
    public async Task FR19_ATenetFolderThatIsALink_LoadsNoRule()
    {
        var outside = Directory.CreateDirectory(Path.Combine(root + "-outside", "tenet")).FullName;
        Directory.CreateDirectory(Path.Combine(outside, "rules"));
        File.WriteAllText(Path.Combine(outside, "rules", "a-rule.yml"), RuleText("a-rule"));
        Directory.Delete(Path.Combine(root, ".tenet"));
        TestLinks.Directory(Path.Combine(root, ".tenet"), outside);

        var loaded = await Store.LoadAllAsync(Token);

        Assert.False(loaded.IsSuccess);
        Assert.Equal(ErrorCode.PathIsLink, loaded.Error.Code);
    }

    [Fact]
    public async Task FR19_ARuleFileThatIsALink_IsNotLoaded()
    {
        var outside = Directory.CreateDirectory(root + "-outside").FullName;
        var target = Path.Combine(outside, "a-rule.yml");
        File.WriteAllText(target, RuleText("a-rule"));
        Directory.CreateDirectory(RulesFolder);
        TestLinks.File(Path.Combine(RulesFolder, "a-rule.yml"), target);

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Empty(loaded.Rules);
        Assert.Equal(ErrorCode.PathIsLink, Assert.Single(loaded.Failures).Error.Code);
    }

    // A FIFO or device reports a length of 0 and is never opened; an empty file is not a rule.
    [Fact]
    public async Task AnEmptyRuleFile_IsNotLoaded()
    {
        WriteRule("a-rule", string.Empty);

        Assert.Single((await Store.LoadAllAsync(Token)).Value.Failures);
    }

    [Fact]
    public async Task FR19_ARuleFileThatIsNotUtf8_IsNotLoaded()
    {
        Directory.CreateDirectory(RulesFolder);
        File.WriteAllBytes(Path.Combine(RulesFolder, "a-rule.yml"), [.. Encoding.UTF8.GetBytes(RuleText("a-rule")), 0xFF, 0xFE]);

        Assert.Single((await Store.LoadAllAsync(Token)).Value.Failures);
    }

    [Fact]
    public async Task Save_WritesTheFile_AndItLoadsBack()
    {
        var rule = Sample("saved-rule");

        var saved = await Store.SaveAsync(rule, Token);
        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.True(saved.IsSuccess, saved.IsSuccess ? null : saved.Error.Message);
        var again = Assert.Single(loaded.Rules);
        Assert.Equal((rule.Id, rule.Summary, rule.Mode, rule.Message), (again.Id, again.Summary, again.Mode, again.Message));
        Assert.True(JsonElement.DeepEquals(rule.Check.Rule, again.Check.Rule));
        Assert.Empty(Directory.GetFiles(RulesFolder, "*.tmp"));
    }

    // DECISIONS P3-9 (w): a new rule file is created, never written over an existing one.
    [Fact]
    public async Task FR09_Create_WritesANewRuleFile_ThatLoadsBack()
    {
        var created = await Store.CreateAsync(Sample("new-rule"), Token);

        Assert.True(created.IsSuccess, created.IsSuccess ? null : created.Error.Message);
        Assert.Equal("new-rule", Assert.Single((await Store.LoadAllAsync(Token)).Value.Rules).Id);
    }

    [Fact]
    public async Task FR09_Create_AnExistingRuleFile_FailsWithRuleIdInUse_AndKeepsIt()
    {
        WriteRule("new-rule", "not even yaml: [");

        var created = await Store.CreateAsync(Sample("new-rule"), Token);

        Assert.False(created.IsSuccess);
        Assert.Equal(ErrorCode.RuleIdInUse, created.Error.Code);
        Assert.Equal("not even yaml: [", File.ReadAllText(Path.Combine(RulesFolder, "new-rule.yml")));
    }

    // DECISIONS P3-9 (x), (y): the id is in use when a rule file or a test file of that id exists in any letter case.
    [Fact]
    public async Task FR09_IdInUse_NoFile_IsNone()
    {
        Assert.Equal(RuleIdUse.None, (await Store.IdInUseAsync("a-rule", Token)).Value);
    }

    [Theory]
    [InlineData("a-rule.yml")]
    [InlineData("A-Rule.YML")]
    [InlineData("a-rule.Yml")]
    public async Task FR09_IdInUse_ARuleFileInAnyLetterCase_IsTheRuleFile(string name)
    {
        Directory.CreateDirectory(RulesFolder);
        File.WriteAllText(Path.Combine(RulesFolder, name), "anything");

        Assert.Equal(RuleIdUse.RuleFile, (await Store.IdInUseAsync("a-rule", Token)).Value);
    }

    [Theory]
    [InlineData("a-rule.test.yml")]
    [InlineData("A-RULE.Test.YML")]
    public async Task FR09_IdInUse_ATestFileInAnyLetterCase_IsTheTestFile(string name)
    {
        Directory.CreateDirectory(Path.Combine(RulesFolder, "tests"));
        File.WriteAllText(Path.Combine(RulesFolder, "tests", name), "anything");

        Assert.Equal(RuleIdUse.TestFile, (await Store.IdInUseAsync("a-rule", Token)).Value);
    }

    [Fact]
    public async Task FR09_IdInUse_OtherIds_AreNotInUse()
    {
        Directory.CreateDirectory(Path.Combine(RulesFolder, "tests"));
        File.WriteAllText(Path.Combine(RulesFolder, "a-rule-2.yml"), "anything");
        File.WriteAllText(Path.Combine(RulesFolder, "tests", "b-rule.test.yml"), "anything");

        Assert.Equal(RuleIdUse.None, (await Store.IdInUseAsync("a-rule", Token)).Value);
    }

    [Fact]
    public async Task FR19_IdInUse_ALinkedRulesFolder_IsAFailure()
    {
        var outside = Directory.CreateDirectory(root + "-outside").FullName;
        TestLinks.Directory(RulesFolder, outside);

        var used = await Store.IdInUseAsync("a-rule", Token);

        Assert.False(used.IsSuccess);
        Assert.Equal(ErrorCode.PathIsLink, used.Error.Code);
    }

    [Fact]
    public async Task Save_ReplacesAnExistingFile()
    {
        await Store.SaveAsync(Sample("saved-rule"), Token);

        await Store.SaveAsync(Sample("saved-rule") with { Mode = RuleMode.Block }, Token);

        Assert.Equal(RuleMode.Block, Assert.Single((await Store.LoadAllAsync(Token)).Value.Rules).Mode);
    }

    [Fact]
    public async Task FR19_SavingARuleThatWouldNotLoad_IsRefused_AndWritesNothing()
    {
        var saved = await Store.SaveAsync(Sample("saved-rule") with { Summary = new string('x', 201) }, Token);

        Assert.False(saved.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, saved.Error.Code);
        Assert.False(File.Exists(Path.Combine(RulesFolder, "saved-rule.yml")));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("con")]
    [InlineData("")]
    public async Task FR19_SavingARuleWhoseIdIsNotASlug_IsRefused(string id)
    {
        var saved = await Store.SaveAsync(Sample("saved-rule") with { Id = id }, Token);

        Assert.False(saved.IsSuccess);
        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
    }

    // DECISIONS G3-b: a rule whose id is only digits is not saved, even when its check belongs to it.
    [Fact]
    public async Task FR19_SavingARuleWhoseIdIsOnlyDigits_IsRefused_SayingWhy()
    {
        var saved = await Store.SaveAsync(Sample("2024"), Token);

        Assert.False(saved.IsSuccess);
        Assert.Contains("not only digits", saved.Error.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SavingARuleWhoseCheckNamesAnotherRule_IsRefused()
    {
        var rule = Sample("saved-rule");

        var saved = await Store.SaveAsync(rule with { Check = rule.Check with { RuleId = "other" } }, Token);

        Assert.False(saved.IsSuccess);
    }

    [Fact]
    public async Task FR19_SavingIntoALinkedRulesFolder_IsRefused()
    {
        var outside = Directory.CreateDirectory(Path.Combine(root + "-outside", "rules")).FullName;
        TestLinks.Directory(RulesFolder, outside);

        var saved = await Store.SaveAsync(Sample("saved-rule"), Token);

        Assert.Equal(ErrorCode.PathIsLink, saved.Error.Code);
        Assert.Empty(Directory.EnumerateFiles(outside));
        Assert.DoesNotContain(root, saved.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    // R-ERR-5 (review of T3.1): a failed write names the rule file and a reason, not a local path or a system message.
    [Fact]
    public async Task FR19_AFailedSave_NamesTheRuleFile_NotALocalPath()
    {
        File.WriteAllText(RulesFolder, "a file where the rules folder should be");

        var saved = await Store.SaveAsync(Sample("saved-rule"), Token);

        Assert.False(saved.IsSuccess);
        Assert.Contains(".tenet/rules/saved-rule.yml", saved.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(root, saved.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('\\', '/'), saved.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    // DECISIONS P3-1 (p): text that is hard to round-trip is saved only when it loads back exactly.
    [Fact]
    public async Task FR19_SavingTrickyText_LoadsBackExactly()
    {
        var rule = Sample("saved-rule") with
        {
            Summary = "true",
            Rationale = "  indented\nline\n\n\n",
            ApprovedBy = "- dash",
            Fix = "a: b\n  c",
            Message = "#not a comment\n",
        };

        var saved = await Store.SaveAsync(rule, Token);
        var again = Assert.Single((await Store.LoadAllAsync(Token)).Value.Rules);

        Assert.True(saved.IsSuccess, saved.IsSuccess ? null : saved.Error.Message);
        Assert.True(RuleFileComparison.Same(rule, again));
    }

    // DECISIONS P3-1 (p): the folder is listed only up to 5,000 entries of any kind.
    [Fact]
    public async Task FR19_MoreThan5000EntriesInTheRulesFolder_LoadsNoRule()
    {
        WriteRule("a-rule", RuleText("a-rule"));
        for (var i = 0; i < 4_999; i++)
        {
            File.WriteAllBytes(Path.Combine(RulesFolder, $"n{i}.txt"), []);
        }

        Assert.Single((await Store.LoadAllAsync(Token)).Value.Rules);

        File.WriteAllBytes(Path.Combine(RulesFolder, "n4999.txt"), []);
        var loaded = await Store.LoadAllAsync(Token);

        Assert.False(loaded.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, loaded.Error.Code);
        Assert.Contains("5000", loaded.Error.Message.Replace(",", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    // DECISIONS P3-1 (p): `a.YML` is reported, not silently ignored, so a rule is never dropped without a word.
    [Theory]
    [InlineData("a-rule.YML")]
    [InlineData("a-rule.Yml")]
    public async Task FR19_AYmlFileInAnotherLetterCase_IsReported(string name)
    {
        Directory.CreateDirectory(RulesFolder);
        File.WriteAllText(Path.Combine(RulesFolder, name), RuleText("a-rule"));

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Empty(loaded.Rules);
        Assert.Contains("letter case", Assert.Single(loaded.Failures).Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR19_ADeviceNameRuleFile_IsReported_AndNotOpened()
    {
        Directory.CreateDirectory(RulesFolder);
        try
        {
            File.WriteAllText(@"\\?\" + Path.Combine(RulesFolder, "nul.yml"), RuleText("nul"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Assert.Skip("This file system does not allow a file named nul.yml: " + exception.Message);
        }

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Empty(loaded.Rules);
        Assert.Single(loaded.Failures);
    }

    [Fact]
    public async Task ARuleFileWithAByteOrderMarkAndCrlfLineEnds_Loads()
    {
        Directory.CreateDirectory(RulesFolder);
        File.WriteAllBytes(
            Path.Combine(RulesFolder, "a-rule.yml"),
            [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(RuleText("a-rule").Replace("\n", "\r\n", StringComparison.Ordinal))]);

        var loaded = (await Store.LoadAllAsync(Token)).Value;

        Assert.Empty(loaded.Failures);
        Assert.Equal("Database access belongs in src/repositories/.", Assert.Single(loaded.Rules).Message);
    }

    internal static string RuleText(string id) =>
        $"""
        id: {id}
        summary: No direct database calls in routes.
        rationale: Keeps queries in one place.
        mode: warn
        learned_from:
          - kind: words
            by: you
        backtest:
          past_catches: 1
          current_hits: 0
        approved_by: you
        approved_at: 2026-12-11
        check:
          engine: ast-grep
          language: typescript
          files: ["src/routes/**/*.ts"]
          rule:
            pattern: db.$METHOD($$$)
        message: Database access belongs in src/repositories/.

        """.ReplaceLineEndings("\n");

    private static RuleFile Sample(string id)
    {
        using var rule = JsonDocument.Parse("""{"pattern":"db.$METHOD($$$)","nthChild":1}""");
        return new RuleFile(
            id,
            "No direct database calls in routes.",
            "Keeps queries in one place.",
            RuleMode.Warn,
            [new WordsOrigin("you")],
            new RuleBacktest(1, 0),
            "you",
            new DateOnly(2026, 12, 11),
            new RuleCheck(id, "typescript", ["src/routes/**/*.ts"], rule.RootElement.Clone()),
            null,
            "Database access belongs in src/repositories/.");
    }

    private void WriteRule(string id, string text)
    {
        Directory.CreateDirectory(RulesFolder);
        File.WriteAllBytes(Path.Combine(RulesFolder, id + ".yml"), Encoding.UTF8.GetBytes(text));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}

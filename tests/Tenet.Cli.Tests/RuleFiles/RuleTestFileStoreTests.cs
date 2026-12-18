using System.Text;
using Tenet.Checks.RuleFiles;
using Tenet.Cli.Init;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.RuleFiles;

// The rule test files of IRuleFileStore over real files with the real GuardedFiles (SPEC.md §5.4, §5.7; DECISIONS
// P3-3 a, f). The tests folder of a repository is untrusted (FR-19): links, oversized files and crowded folders are
// refused (R-TEST-11).
public sealed class RuleTestFileStoreTests : IDisposable
{
    private static readonly Redactor Redactor = Redactor.Create([]).Value;

    private readonly string root = Path.Combine(Path.GetTempPath(), "tenet-tests-ruletests-" + Guid.NewGuid().ToString("N"));

    public RuleTestFileStoreTests() => Directory.CreateDirectory(Path.Combine(root, ".tenet"));

    private string TestsFolder => Path.Combine(root, ".tenet", "rules", "tests");

    private YamlRuleFileStore Store => new(root, new GuardedFiles());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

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
    public async Task NoTestsFolder_LoadsNoTestFile()
    {
        var loaded = await Store.LoadAllTestsAsync(Token);

        Assert.Empty(loaded.Value.Tests);
        Assert.Empty(loaded.Value.Failures);
        Assert.Null((await Store.LoadTestsAsync("a-rule", Token)).Value);
    }

    [Fact]
    public async Task FR18_GoodFilesLoad_AndABadFileIsReported_WithItsRuleId()
    {
        WriteTests("a-rule", TestText("a-rule"));
        WriteTests("b-rule", TestText("b-rule"));
        WriteTests("bad-rule", "id: bad-rule\nvalid: []\ninvalid: []\n");
        File.WriteAllText(Path.Combine(TestsFolder, "README.md"), "notes");

        var loaded = (await Store.LoadAllTestsAsync(Token)).Value;

        Assert.Equal(["a-rule", "b-rule"], loaded.Tests.Select(tests => tests.Id));
        var failure = Assert.Single(loaded.Failures);
        Assert.Equal("bad-rule", failure.RuleId);
        Assert.Equal(ErrorCode.ConfigInvalid, failure.Error.Code);
        Assert.Contains(".tenet/rules/tests/bad-rule.test.yml", failure.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR18_OneTestFile_Loads_ById()
    {
        WriteTests("a-rule", TestText("a-rule"));

        var tests = (await Store.LoadTestsAsync("a-rule", Token)).Value;

        Assert.Equal(["db.query(1);"], tests!.Invalid);
    }

    // DECISIONS G3-b: an id of only digits is not a rule id, so its test file is not read.
    [Fact]
    public async Task FR19_TheTestsOfAnIdOfOnlyDigits_AreNotLoaded_SayingWhy()
    {
        WriteTests("2024", TestText("2024"));

        var loaded = await Store.LoadTestsAsync("2024", Token);

        Assert.False(loaded.IsSuccess);
        Assert.Contains("not only digits", loaded.Error.Message, StringComparison.Ordinal);
    }

    // P3-3 (a): a name that is not `<slug>.test.yml` is reported without its name, and without a rule id.
    [Theory]
    [InlineData("SECRETVALUE.test.yml")]
    [InlineData("a-rule.yml")]
    [InlineData("a-rule.test.YML")]
    [InlineData("nul-x..test.yml")]
    [InlineData("2024.test.yml")]
    public async Task FR19_AFileNameThatIsNotASlugTestFile_IsReported_WithoutItsName(string name)
    {
        Directory.CreateDirectory(TestsFolder);
        File.WriteAllText(Path.Combine(TestsFolder, name), TestText("a-rule"));

        var failure = Assert.Single((await Store.LoadAllTestsAsync(Token)).Value.Failures);

        Assert.Null(failure.RuleId);
        Assert.DoesNotContain(name.Split('.')[0], failure.Error.Message, StringComparison.Ordinal);
        Assert.Contains(".tenet/rules/tests", failure.Error.Message, StringComparison.Ordinal);
    }

    // R-SEC-16, P3-3 (a): 256 KiB per test file, enforced while reading; a test just over the limit.
    [Fact]
    public async Task FR19_ATestFileOver256KiB_IsNotLoaded()
    {
        var text = TestText("big-rule");
        var padding = (256 * 1024) - Encoding.UTF8.GetByteCount(text);
        WriteTests("big-rule", text + "#" + new string('x', padding - 2) + "\n");
        Assert.Single((await Store.LoadAllTestsAsync(Token)).Value.Tests);

        WriteTests("big-rule", text + "#" + new string('x', padding - 1) + "\n");
        var loaded = (await Store.LoadAllTestsAsync(Token)).Value;

        Assert.Empty(loaded.Tests);
        Assert.Contains(".tenet/rules/tests/big-rule.test.yml", Assert.Single(loaded.Failures).Error.Message, StringComparison.Ordinal);
        Assert.False((await Store.LoadTestsAsync("big-rule", Token)).IsSuccess);
    }

    // P3-3 (a): at most 500 test files; more is a folder error and no test file loads.
    [Fact]
    public async Task FR19_MoreThan500TestFiles_LoadsNoTestFile()
    {
        Directory.CreateDirectory(TestsFolder);
        for (var i = 0; i < 500; i++)
        {
            WriteTests($"r{i}", TestText($"r{i}"));
        }

        Assert.Equal(500, (await Store.LoadAllTestsAsync(Token)).Value.Tests.Count);

        WriteTests("r500", TestText("r500"));
        var loaded = await Store.LoadAllTestsAsync(Token);

        Assert.False(loaded.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, loaded.Error.Code);
        Assert.Contains("500", loaded.Error.Message, StringComparison.Ordinal);
    }

    // P3-3 (a): the folder is listed only up to 5,000 entries of any kind.
    [Fact]
    public async Task FR19_MoreThan5000EntriesInTheTestsFolder_LoadsNoTestFile()
    {
        WriteTests("a-rule", TestText("a-rule"));
        for (var i = 0; i < 4_999; i++)
        {
            File.WriteAllBytes(Path.Combine(TestsFolder, $"n{i}.txt"), []);
        }

        Assert.Single((await Store.LoadAllTestsAsync(Token)).Value.Tests);

        File.WriteAllBytes(Path.Combine(TestsFolder, "n4999.txt"), []);
        var loaded = await Store.LoadAllTestsAsync(Token);

        Assert.False(loaded.IsSuccess);
        Assert.Contains("5000", loaded.Error.Message.Replace(",", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR19_ATestsFolderThatIsALink_LoadsNoTestFile()
    {
        var outside = Directory.CreateDirectory(Path.Combine(root + "-outside", "tests")).FullName;
        File.WriteAllText(Path.Combine(outside, "a-rule.test.yml"), TestText("a-rule"));
        Directory.CreateDirectory(Path.GetDirectoryName(TestsFolder)!);
        TestLinks.Directory(TestsFolder, outside);

        var all = await Store.LoadAllTestsAsync(Token);
        var one = await Store.LoadTestsAsync("a-rule", Token);

        Assert.Equal(ErrorCode.PathIsLink, all.Error.Code);
        Assert.Equal(ErrorCode.PathIsLink, one.Error.Code);
    }

    [Fact]
    public async Task FR19_ARulesFolderThatIsALink_LoadsNoTestFile()
    {
        var outside = Directory.CreateDirectory(Path.Combine(root + "-outside", "rules", "tests")).FullName;
        File.WriteAllText(Path.Combine(outside, "a-rule.test.yml"), TestText("a-rule"));
        TestLinks.Directory(Path.Combine(root, ".tenet", "rules"), Path.GetDirectoryName(outside)!);

        Assert.Equal(ErrorCode.PathIsLink, (await Store.LoadAllTestsAsync(Token)).Error.Code);
    }

    [Fact]
    public async Task FR19_ATestFileThatIsALink_IsNotLoaded()
    {
        var outside = Directory.CreateDirectory(root + "-outside").FullName;
        var target = Path.Combine(outside, "a-rule.test.yml");
        File.WriteAllText(target, TestText("a-rule"));
        Directory.CreateDirectory(TestsFolder);
        TestLinks.File(Path.Combine(TestsFolder, "a-rule.test.yml"), target);

        var loaded = (await Store.LoadAllTestsAsync(Token)).Value;

        Assert.Empty(loaded.Tests);
        Assert.Equal(ErrorCode.PathIsLink, Assert.Single(loaded.Failures).Error.Code);
        Assert.Equal(ErrorCode.PathIsLink, (await Store.LoadTestsAsync("a-rule", Token)).Error.Code);
    }

    [Fact]
    public async Task LoadingOne_RefusesAnIdThatIsNotASlug()
    {
        var loaded = await Store.LoadTestsAsync("../escape", Token);

        Assert.Equal(ErrorCode.ConfigInvalid, loaded.Error.Code);
    }

    [Fact]
    public async Task FR18_Save_WritesTheFile_AndItLoadsBack()
    {
        var saved = await Store.SaveTestsAsync("a-rule", [Redactor.Redact("ok();\n")], [Redactor.Redact("db.query(1);\r\n")], Token);

        Assert.True(saved.IsSuccess, saved.IsSuccess ? null : saved.Error.Message);
        var tests = (await Store.LoadTestsAsync("a-rule", Token)).Value!;
        Assert.Equal(["ok();\n"], tests.Valid);
        Assert.Equal(["db.query(1);\r\n"], tests.Invalid);
        Assert.Empty(Directory.GetFiles(TestsFolder, "*.tmp"));
    }

    // SPEC.md §8: the cases are redacted before they are written; the store takes only redacted text.
    [Fact]
    public async Task FR15_SavedCases_HoldTheRedactedText()
    {
        var secret = "sk-ant-api03-" + new string('A', 90);

        await Store.SaveTestsAsync("a-rule", [], [Redactor.Redact($"const key = \"{secret}\";")], Token);

        var text = await File.ReadAllTextAsync(Path.Combine(TestsFolder, "a-rule.test.yml"), Token);
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR19_SavingTestsThatWouldNotLoad_IsRefused_AndWritesNothing()
    {
        var noInvalid = await Store.SaveTestsAsync("a-rule", [Redactor.Redact("ok();")], [], Token);
        var bell = await Store.SaveTestsAsync("a-rule", [], [Redactor.Redact("a\u0007b")], Token);
        var badId = await Store.SaveTestsAsync("../escape", [], [Redactor.Redact("x")], Token);
        var digitsId = await Store.SaveTestsAsync("2024", [], [Redactor.Redact("x")], Token);

        Assert.Equal(ErrorCode.ConfigInvalid, noInvalid.Error.Code);
        Assert.Equal(ErrorCode.ConfigInvalid, bell.Error.Code);
        Assert.Equal(ErrorCode.ConfigInvalid, badId.Error.Code);
        Assert.Equal(ErrorCode.ConfigInvalid, digitsId.Error.Code);
        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task FR19_SavingIntoALinkedTestsFolder_IsRefused()
    {
        var outside = Directory.CreateDirectory(Path.Combine(root + "-outside", "tests")).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(TestsFolder)!);
        TestLinks.Directory(TestsFolder, outside);

        var saved = await Store.SaveTestsAsync("a-rule", [], [Redactor.Redact("x")], Token);

        Assert.Equal(ErrorCode.PathIsLink, saved.Error.Code);
        Assert.Empty(Directory.EnumerateFiles(outside));
        Assert.DoesNotContain(root, saved.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    internal static string TestText(string id) => $"id: {id}\nvalid:\n  - |\n    ok();\ninvalid:\n  - \"db.query(1);\"\n";

    private void WriteTests(string id, string text)
    {
        Directory.CreateDirectory(TestsFolder);
        File.WriteAllBytes(Path.Combine(TestsFolder, id + ".test.yml"), Encoding.UTF8.GetBytes(text));
    }
}

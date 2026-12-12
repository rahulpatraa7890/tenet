using Tenet.Cli.Doctor;
using Tenet.Core.Checks;
using Tenet.Core.Doctor;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Doctor;

// SPEC.md §7.14 "every rule file loads" (DECISIONS T1.16-a, P3-1 m).
public sealed class RuleFilesDiagnosticTests
{
    [Fact]
    public async Task NoRuleFiles_IsOk()
    {
        var result = await Run(Result<RuleFileSet>.Success(new RuleFileSet([], [])));

        Assert.Equal(DiagnosticStatus.Ok, result.Status);
    }

    [Fact]
    public async Task EveryRuleFileLoading_IsOk_WithTheCount()
    {
        var rules = Enumerable.Range(0, 3).Select(_ => Sample()).ToList();

        var result = await Run(Result<RuleFileSet>.Success(new RuleFileSet(rules, [])));

        Assert.Equal(DiagnosticStatus.Ok, result.Status);
        Assert.Contains("3", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR19_ARuleFileThatDoesNotLoad_Fails_AndNamesTheProblem()
    {
        var failure = new Error(ErrorCode.ConfigInvalid, ".tenet/rules/bad.yml: line 3, column 1: unknown key.");

        var result = await Run(Result<RuleFileSet>.Success(new RuleFileSet([Sample()], [new RuleFileFailure("bad", failure)])));

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains(".tenet/rules/bad.yml: line 3, column 1: unknown key.", result.Message, StringComparison.Ordinal);
        Assert.Contains("not enforced", result.FixHint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR19_ARulesFolderThatCannotBeLoaded_Fails()
    {
        var result = await Run(Result<RuleFileSet>.Failure(new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.")));

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains(".tenet/rules is a link.", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheName_IsRuleFiles() => Assert.Equal("rule-files", new RuleFilesDiagnostic(new FakeStore(Result<RuleFileSet>.Success(new RuleFileSet([], [])))).Name);

    private static Task<DiagnosticResult> Run(Result<RuleFileSet> loaded) =>
        new RuleFilesDiagnostic(new FakeStore(loaded)).RunAsync(TestContext.Current.CancellationToken);

    private static RuleFile Sample()
    {
        using var rule = System.Text.Json.JsonDocument.Parse("""{"kind":"x"}""");
        return new RuleFile(
            "a", "s", "r", Core.Domain.RuleMode.Warn, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you",
            new DateOnly(2026, 12, 11), new RuleCheck("a", "typescript", ["src/*.ts"], rule.RootElement.Clone()), null, "m");
    }

    private sealed class FakeStore(Result<RuleFileSet> loaded) : IRuleFileStore
    {
        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(loaded);

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new NotSupportedException("doctor only reads");

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("rule-files reads only rule files");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("rule-files reads only rule files");

        public Task<Result> SaveTestsAsync(
            string ruleId,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> valid,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> invalid,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("doctor only reads");
    }
}

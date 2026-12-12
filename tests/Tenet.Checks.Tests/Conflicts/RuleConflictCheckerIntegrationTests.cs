using Tenet.Checks.AstGrep;
using Tenet.Checks.Conflicts;
using Tenet.Checks.Tests.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.Conflicts;

/// <summary>The conflict check against the real pinned ast-grep (SPEC.md §7.7; FR-9).</summary>
[Trait("Category", "Integration")]
public sealed class RuleConflictCheckerIntegrationTests
{
    [Fact]
    public async Task FR09_ACandidateWhoseAfterCodeBreaksAnApprovedRule_HasAConflict()
    {
        var approved = new RuleFile(
            "no-console-log", "s", "r", RuleMode.Block, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you",
            new DateOnly(2026, 12, 11), PinnedAstGrep.Rule("no-console-log", """{"pattern": "console.log($$$)"}""", ["src/**/*.ts"]), null, "m");
        var engine = new AstGrepCheckEngine(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);
        var store = new FixedStore(Result<RuleFileSet>.Success(new RuleFileSet([approved], [])));
        var redactor = Redactor.Create([]).Value;

        var result = await new RuleConflictChecker(store, engine).FindAsync(
            "typescript",
            [redactor.Redact("logger.info(order);\n"), redactor.Redact("const a = 1;\nconsole.log(order);\n")],
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal([new RuleConflict("no-console-log", 1, 2)], result.Value);
    }

    private sealed class FixedStore(Result<RuleFileSet> loaded) : IRuleFileStore
    {
        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(loaded);

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check only reads");

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check reads only rule files");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check reads only rule files");

        public Task<Result> SaveTestsAsync(
            string ruleId,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> valid,
            IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> invalid,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("the conflict check only reads");
    }
}

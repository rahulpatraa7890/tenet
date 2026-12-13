using Tenet.Checks.AstGrep;
using Tenet.Checks.Tests.AstGrep;
using Tenet.Core.Checks;
using Tenet.Core.Processes;

namespace Tenet.Checks.Tests;

/// <summary>
/// Tenet's own glob matcher picks the commits a backtest reads, so it must pick exactly the files the pinned ast-grep
/// runs a rule on (SPEC.md §7.6; DECISIONS P3-6 (d)): each glob is run through both on the same files.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RuleFileMatcherContractTests
{
    private static readonly string[] Files =
    [
        "a.ts", "b.ts", "x.ts", "src/b.ts", "src/xb.ts", "src/x/c.ts", "ab/c.ts", ".hid/d.ts", "src/.e.ts", "a.js", "src/b.tsx",
    ];

    private readonly AstGrepCheckEngine engine =
        new(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), PinnedAstGrep.Paths);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("*.ts")]
    [InlineData("**/*.ts")]
    [InlineData("**")]
    [InlineData("*")]
    [InlineData("src/*.ts")]
    [InlineData("src/**")]
    [InlineData("src/**/*.ts")]
    [InlineData("src/x/**")]
    [InlineData("src/x/**/c.ts")]
    [InlineData("**/c.ts")]
    [InlineData("**/src/b.ts")]
    [InlineData("ab/**/c.ts")]
    [InlineData("*/b.ts")]
    [InlineData("src**")]
    [InlineData("a**")]
    [InlineData("**a.ts")]
    [InlineData("src/**b.ts")]
    [InlineData("src*c.ts")]
    [InlineData("src?b.ts")]
    [InlineData("?.ts")]
    [InlineData("[ab].ts")]
    [InlineData("[a-b].ts")]
    [InlineData("[!a].ts")]
    [InlineData("[^a].ts")]
    [InlineData("[]a].ts")]
    [InlineData("{a,src/b}.ts")]
    [InlineData("{a,{b,x}}.ts")]
    [InlineData("{*.ts,foo}")]
    [InlineData("{}")]
    [InlineData("a{b,}.ts")]
    [InlineData("{src/,}*/c.ts")]
    [InlineData("{,ab/}c.ts")]
    [InlineData("a{}.ts")]
    [InlineData("{**/a,b}.ts")]
    [InlineData("{x,**/c}.ts")]
    [InlineData("src/{**/c,b}.ts")]
    [InlineData("{src/,}**/c.ts")]
    [InlineData("SRC/*.ts")]
    [InlineData("A.ts")]
    [InlineData("**/.e.ts")]
    [InlineData("*.e.ts")]
    [InlineData("src")]
    [InlineData("a.ts/**")]
    [InlineData("a.(ts)")]
    [InlineData("a+.ts")]
    public async Task FR08_TheMatcher_PicksTheFilesAstGrepRunsTheRuleOn(string glob)
    {
        using var repo = new ScratchFolder();
        foreach (var file in Files)
        {
            repo.Write(file, "foo();\n");
        }

        repo.Write("a.(ts)", "foo();\n");
        repo.Write("aa.ts", "foo();\n");
        string[] files = [.. Files, "a.(ts)", "aa.ts"];
        var rule = PinnedAstGrep.Rule("r", """{"pattern": "foo()"}""", [glob]);

        var run = await engine.RunAsync([rule], repo.Root, files, Token);

        Assert.True(run.IsSuccess, run.IsSuccess ? null : run.Error.Message);
        var astGrep = run.Value.Select(hit => hit.File).Order(StringComparer.Ordinal).ToArray();
        var matcher = RuleFileMatcher.For(rule);
        var ours = files.Where(matcher.Matches).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(string.Join(" ", astGrep), string.Join(" ", ours));
    }
}

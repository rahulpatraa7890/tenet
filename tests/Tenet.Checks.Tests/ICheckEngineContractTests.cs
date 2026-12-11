using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests;

/// <summary>
/// What every <see cref="ICheckEngine"/> must do (SPEC.md §6, §7.8; DECISIONS P3-2). An engine's test class derives from
/// this one unchanged and supplies a rule that hits <see cref="MatchedCode"/>, and a rule the engine rejects.
/// </summary>
public abstract class ICheckEngineContractTests
{
    /// <summary>One line of code that <see cref="MatchingRule"/> hits.</summary>
    protected abstract string MatchedCode { get; }

    /// <summary>One line of code that <see cref="MatchingRule"/> does not hit.</summary>
    protected abstract string UnmatchedCode { get; }

    /// <summary>The file extension the engine reads as the rules' language, with its dot.</summary>
    protected abstract string Extension { get; }

    protected abstract ICheckEngine CreateEngine();

    /// <summary>A rule with this id that hits <see cref="MatchedCode"/> in files matching <paramref name="files"/>.</summary>
    protected abstract RuleCheck MatchingRule(string id, IReadOnlyList<string> files);

    /// <summary>A rule with this id that the engine does not accept.</summary>
    protected abstract RuleCheck InvalidRule(string id);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Name_IsSet()
    {
        Assert.False(string.IsNullOrWhiteSpace(CreateEngine().Name));
    }

    [Fact]
    public async Task ValidRule_Validates()
    {
        var result = await CreateEngine().ValidateAsync(MatchingRule("valid", ["**/*"]), Token);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task InvalidRule_IsRuleInvalid()
    {
        var result = await CreateEngine().ValidateAsync(InvalidRule("broken"), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, result.Error.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Error.Message));
    }

    // SPEC.md §1: a hit's line is 1-based and its file repo-relative with forward slashes.
    [Fact]
    public async Task FR10_Run_GivesOneBasedLinesAndRepoRelativeForwardSlashPaths()
    {
        using var repo = new ScratchFolder();
        var file = $"src/routes/orders{Extension}";
        repo.Write(file, $"{UnmatchedCode}\n{MatchedCode}\n");

        var result = await CreateEngine().RunAsync([MatchingRule("r1", ["src/**"])], repo.Root, [file], Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r1", file, 2)], result.Value);
    }

    // R-PERF-3: one run takes many rules; each rule is applied only to the files its globs name.
    [Fact]
    public async Task FR10_Run_WithManyRules_AppliesEachRuleToItsOwnFiles()
    {
        using var repo = new ScratchFolder();
        var routes = $"src/routes/a{Extension}";
        var lib = $"lib/b{Extension}";
        repo.Write(routes, $"{MatchedCode}\n");
        repo.Write(lib, $"{UnmatchedCode}\n{MatchedCode}\n");
        RuleCheck[] rules = [MatchingRule("routes-only", ["src/routes/**"]), MatchingRule("lib-only", ["lib/**"])];

        var result = await CreateEngine().RunAsync(rules, repo.Root, [routes, lib], Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [new Hit("lib-only", lib, 2), new Hit("routes-only", routes, 1)],
            result.Value.OrderBy(hit => hit.RuleId, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Run_WithNoRules_GivesNoHits()
    {
        using var repo = new ScratchFolder();
        var file = $"a{Extension}";
        repo.Write(file, $"{MatchedCode}\n");

        var result = await CreateEngine().RunAsync([], repo.Root, [file], Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    // No files means nothing to check, never "the whole folder".
    [Fact]
    public async Task Run_WithNoFiles_GivesNoHits()
    {
        using var repo = new ScratchFolder();
        repo.Write($"a{Extension}", $"{MatchedCode}\n");

        var result = await CreateEngine().RunAsync([MatchingRule("r1", ["**/*"])], repo.Root, [], Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task Run_WithAnInvalidRule_IsRuleInvalid()
    {
        using var repo = new ScratchFolder();
        var file = $"a{Extension}";
        repo.Write(file, $"{MatchedCode}\n");

        var result = await CreateEngine().RunAsync([MatchingRule("good", ["**/*"]), InvalidRule("bad")], repo.Root, [file], Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, result.Error.Code);
    }

    // Rule tests and the conflict check run rules on snippets: a hit has no file, and file globs do not apply.
    [Fact]
    public async Task FR18_Snippet_GivesHitsWithNoFileAndOneBasedLines()
    {
        var result = await CreateEngine().RunOnSnippetAsync(
            [MatchingRule("r1", ["src/routes/**"])], $"{UnmatchedCode}\n{MatchedCode}\n", Token);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r1", string.Empty, 2)], result.Value);
    }

    [Fact]
    public async Task Snippet_WithNoMatch_GivesNoHits()
    {
        var result = await CreateEngine().RunOnSnippetAsync([MatchingRule("r1", ["**/*"])], $"{UnmatchedCode}\n", Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task Snippet_WithManyRules_GivesEachRulesHits()
    {
        RuleCheck[] rules = [MatchingRule("first", ["**/*"]), MatchingRule("second", ["**/*"])];

        var result = await CreateEngine().RunOnSnippetAsync(rules, $"{MatchedCode}\n", Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(["first", "second"], result.Value.Select(hit => hit.RuleId).Order(StringComparer.Ordinal));
    }
}

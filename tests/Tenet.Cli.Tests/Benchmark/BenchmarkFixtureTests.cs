namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The benchmark fixture of SPEC.md §7.23 (DECISIONS W4-f T4.12-1): generated at test time by a seeded generator, never
/// committed; 5,000 TypeScript files, 50 rules of realistic shapes each with its test file, and 20 changed files with a
/// few hunks each. These tests run the generator in memory only, so they run with the ordinary tests.
/// </summary>
public sealed class BenchmarkFixtureTests
{
    private static readonly BenchmarkFixture Fixture = BenchmarkFixture.Generate(BenchmarkFixture.Seed);

    [Fact]
    public void TheSameSeed_GivesTheSameFixture()
    {
        var again = BenchmarkFixture.Generate(BenchmarkFixture.Seed);

        Assert.Equal(Fixture.SourceFiles, again.SourceFiles);
        Assert.Equal(Fixture.RuleFiles, again.RuleFiles);
        Assert.Equal(Fixture.ChangedFiles, again.ChangedFiles);
    }

    [Fact]
    public void AnotherSeed_GivesOtherFiles()
    {
        var other = BenchmarkFixture.Generate(BenchmarkFixture.Seed + 1);

        Assert.NotEqual(Fixture.SourceFiles, other.SourceFiles);
    }

    [Fact]
    public void ItHolds5000TypeScriptFiles_UnderSrc_WithDistinctPaths()
    {
        Assert.Equal(5_000, Fixture.SourceFiles.Count);
        Assert.All(Fixture.SourceFiles, file => Assert.Matches("^src/[a-z0-9/]+\\.ts$", file.Path));
        Assert.Equal(5_000, Fixture.SourceFiles.Select(file => file.Path).Distinct(StringComparer.Ordinal).Count());
    }

    // ARCHITECTURE.md §8 shapes: a pattern, kind + has, a regex, and an import source.
    [Fact]
    public void ItHolds50Rules_OfEveryShape_EachWithItsTestFile()
    {
        Assert.Equal(50, Fixture.Rules.Count);
        Assert.Equal(50, Fixture.Rules.Select(rule => rule.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Enum.GetValues<BenchmarkRuleShape>(), shape => Assert.True(Fixture.Rules.Count(rule => rule.Shape == shape) >= 12, shape.ToString()));

        foreach (var rule in Fixture.Rules)
        {
            Assert.Contains(Fixture.RuleFiles, file => file.Path == $".tenet/rules/{rule.Id}.yml" && file.Content.StartsWith($"id: {rule.Id}\n", StringComparison.Ordinal));
            Assert.Contains(Fixture.RuleFiles, file => file.Path == $".tenet/rules/tests/{rule.Id}.test.yml");
        }

        Assert.Equal(100, Fixture.RuleFiles.Count);
    }

    [Fact]
    public void ItChanges20OfItsFiles_EachWithSeveralHunks_AndAViolationOfARuleThatAppliesToIt()
    {
        var sources = Fixture.SourceFiles.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);

        Assert.Equal(20, Fixture.ChangedFiles.Count);
        Assert.Equal(20, Fixture.ChangedFiles.Select(file => file.Path).Distinct(StringComparer.Ordinal).Count());
        foreach (var changed in Fixture.ChangedFiles)
        {
            var before = sources[changed.Path].Split('\n');
            var after = changed.Content.Split('\n');
            Assert.True(CountHunks(before, after) >= 3, changed.Path);
            Assert.Contains(Fixture.Rules, rule => rule.AppliesTo(changed.Path) && changed.Content.Contains(rule.Invalid, StringComparison.Ordinal) && !sources[changed.Path].Contains(rule.Invalid, StringComparison.Ordinal));
        }

        Assert.Contains(Fixture.ChangedFiles, file => file.Path == Fixture.EditedFile);
    }

    // A hunk here is a run of added lines: every change of the generator inserts lines between top-level blocks.
    private static int CountHunks(string[] before, string[] after)
    {
        var hunks = 0;
        var inHunk = false;
        var i = 0;
        foreach (var line in after)
        {
            if (i < before.Length && line == before[i])
            {
                i++;
                inHunk = false;
            }
            else if (!inHunk)
            {
                hunks++;
                inHunk = true;
            }
        }

        Assert.Equal(before.Length, i);
        return hunks;
    }
}

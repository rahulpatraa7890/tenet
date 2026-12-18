namespace Tenet.Cli.Tests.Benchmark;

/// <summary>A file of the benchmark fixture: its repo-relative path (forward slashes) and its text.</summary>
internal sealed record FixtureFile(string Path, string Content);

/// <summary>The realistic rule shapes of ARCHITECTURE.md §8 the benchmark fixture uses (SPEC.md §7.23).</summary>
internal enum BenchmarkRuleShape
{
    /// <summary>An ast-grep <c>pattern</c>.</summary>
    Pattern,

    /// <summary>A <c>kind</c> with a <c>has</c> on one of its fields.</summary>
    KindHas,

    /// <summary>A <c>regex</c> on the text of a node kind.</summary>
    Regex,

    /// <summary>An import whose <c>source</c> matches a regex.</summary>
    ImportSource,
}

/// <summary>
/// One generated rule of the benchmark fixture: its <c>check.rule</c> YAML (indented under <c>rule:</c>), the folder its
/// <c>files</c> glob covers, and one line that breaks it and one that does not.
/// </summary>
internal sealed record BenchmarkRule(string Id, BenchmarkRuleShape Shape, string Folder, string RuleYaml, string Invalid, string Valid)
{
    /// <summary>The rule's single <c>files</c> glob.</summary>
    public string FilesGlob => Folder + "**/*.ts";

    /// <summary>Whether the rule's glob covers <paramref name="path"/>.</summary>
    public bool AppliesTo(string path) =>
        path.StartsWith(Folder, StringComparison.Ordinal) && path.EndsWith(".ts", StringComparison.Ordinal);

    /// <summary>The rule file, <c>.tenet/rules/&lt;id&gt;.yml</c>, approved and in <c>warn</c> mode.</summary>
    public string RuleFileText() =>
        $"""
        id: {Id}
        summary: Generated benchmark rule {Id}.
        rationale: Exercises the check run on the benchmark fixture.
        mode: warn
        learned_from:
          - kind: words
            by: you
        backtest:
          past_catches: 1
          current_hits: 0
        approved_by: you
        approved_at: 2026-12-18
        check:
          engine: ast-grep
          language: typescript
          files: ["{FilesGlob}"]
          rule:
        {RuleYaml}
        message: Do not use the legacy form that {Id} forbids.

        """.ReplaceLineEndings("\n");

    /// <summary>The rule's test file, <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> (SPEC.md §5.4).</summary>
    public string TestFileText() =>
        $"id: {Id}\nvalid:\n  - |\n    {Valid}\ninvalid:\n  - |\n    {Invalid}\n";
}

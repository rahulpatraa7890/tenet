namespace Tenet.Checks.Tests.RuleFiles;

/// <summary>A valid rule file (ARCHITECTURE.md §8), and copies of it with one part changed, for the hostile fixtures (R-TEST-11).</summary>
internal static class RuleYaml
{
    public const string Id = "db-via-repository";

    // Line feeds only, whatever line endings git checks this file out with.
    public static readonly string Valid = Raw.ReplaceLineEndings("\n");

    private const string Raw =
        """
        id: db-via-repository
        summary: Route files must not call the database directly; use the repository layer.
        rationale: Keeps queries in one place so they can be tested and changed without touching routes.
        mode: warn
        learned_from:
          - kind: silent_git
            commits: [a1b2c3d, e4f5a6b, 9c8d7e6]
          - kind: chat
            session: 0f3c2a9e-7b41-4d2e-9a6c-5e8b1d4f7a20
        backtest:
          past_catches: 7
          current_hits: 0
        approved_by: you
        approved_at: 2026-11-25
        check:
          engine: ast-grep
          language: typescript
          files: ["src/routes/**/*.ts"]
          rule:
            any:
              - kind: import_statement
                has:
                  field: source
                  regex: "(/|[\"'])db(/|[\"'])|prisma"
              - pattern: db.$METHOD($$$)
        message: >
          Database access belongs in src/repositories/. Move this call into a repository
          function and call that from the route.

        """;

    /// <summary>The valid file with <paramref name="oldText"/> replaced; fails when the text is not there exactly once.</summary>
    public static string With(string oldText, string newText)
    {
        var first = Valid.IndexOf(oldText, StringComparison.Ordinal);
        Assert.True(first >= 0 && Valid.IndexOf(oldText, first + 1, StringComparison.Ordinal) < 0, $"'{oldText}' is not in the sample exactly once.");
        return Valid.Replace(oldText, newText, StringComparison.Ordinal);
    }

    /// <summary>The valid file with its <c>check.rule</c> replaced by <paramref name="rule"/>, indented under the <c>rule:</c> key.</summary>
    public static string WithRule(string rule)
    {
        var start = Valid.IndexOf("  rule:\n", StringComparison.Ordinal);
        var end = Valid.IndexOf("message:", StringComparison.Ordinal);
        var indented = string.Concat(rule.Split('\n').Where(line => line.Length > 0).Select(line => "    " + line + "\n"));
        return Valid[..start] + "  rule:\n" + indented + Valid[end..];
    }
}

using Tenet.Checks.FailureMessages;
using Tenet.Checks.RuleTests;
using Tenet.Checks.Runs;
using Tenet.Cli.Check;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Check;

// The three output formats of `tenet check` (SPEC.md §2; DECISIONS W4-d T4.5 (4), (5), (9), W4-f T4.5-3): the shapes are
// public contract, and repository text never escapes its place (terminal escapes, workflow-command injection).
public sealed class CheckReportWriterTests
{
    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private static readonly CheckReport Full = new(
        new CheckRunResult(
            [
                Reported(7, "no-db", "src/a.ts", 3, "Use the repository.", RuleMode.Block),
                Reported(8, "no-console", "src/b.ts", 1, "Use the logger.", RuleMode.Warn),
            ],
            [new HitFilterNotice("src/c.ts", 0, "file too large to read")],
            [new UnusedSuppression("src/d.ts", 4, "no-db")],
            ["no-db", "no-console"]),
        [new RuleFileFailure("bad-rule", new Error(ErrorCode.ConfigInvalid, "bad rule file"))],
        new RuleTestReport(
            [new RuleTestOutcome("no-db", 1, 1, []), new RuleTestOutcome("no-console", 1, 1, ["invalid case 1 is not hit"])],
            [],
            ["tests/orphan.test.yml: no rule"]));

    private static readonly CheckReport Empty = new(new CheckRunResult([], [], [], []), [], null);

    [Fact]
    public async Task FR10_Json_HasTheVersion1Shape()
    {
        var (output, error) = await WriteAsync(new CheckJsonWriter(), Full);

        Assert.Equal(
            """
            {
              "version": 1,
              "violations": [
                {
                  "id": 7,
                  "rule_id": "no-db",
                  "mode": "block",
                  "file": "src/a.ts",
                  "line": 3,
                  "message": "Use the repository."
                },
                {
                  "id": 8,
                  "rule_id": "no-console",
                  "mode": "warn",
                  "file": "src/b.ts",
                  "line": 1,
                  "message": "Use the logger."
                }
              ],
              "unused_suppressions": [
                {
                  "file": "src/d.ts",
                  "line": 4,
                  "rule_id": "no-db"
                }
              ],
              "notices": [
                {
                  "file": ".tenet/rules/bad-rule.yml",
                  "line": 0,
                  "message": "bad rule file"
                },
                {
                  "file": "src/c.ts",
                  "line": 0,
                  "message": "file too large to read"
                }
              ],
              "rule_tests": {
                "passed": 1,
                "failed": [
                  {
                    "rule_id": "no-console",
                    "problems": [
                      "invalid case 1 is not hit"
                    ]
                  },
                  {
                    "rule_id": null,
                    "problems": [
                      "tests/orphan.test.yml: no rule"
                    ]
                  }
                ]
              }
            }

            """.ReplaceLineEndings("\n"),
            output.ReplaceLineEndings("\n"));
        Assert.Equal("", error);
    }

    [Fact]
    public async Task FR10_Json_WithoutCi_HasNullRuleTests_AndEmptyLists()
    {
        var (output, _) = await WriteAsync(new CheckJsonWriter(), Empty);

        Assert.Equal(
            "{\n  \"version\": 1,\n  \"violations\": [],\n  \"unused_suppressions\": [],\n  \"notices\": [],\n  \"rule_tests\": null\n}\n",
            output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task FR10_Github_WritesOneWorkflowCommandPerItem()
    {
        var (output, error) = await WriteAsync(new CheckGithubWriter(), Full);

        Assert.Equal(
            """
            ::error title=tenet::bad rule file
            ::error title=tenet::fail no-console: invalid case 1 is not hit
            ::error title=tenet::fail tests/orphan.test.yml: no rule
            ::error file=src/a.ts,line=3,title=tenet::[no-db] Use the repository.
            ::warning file=src/b.ts,line=1,title=tenet::[no-console] Use the logger.
            ::notice file=src/d.ts,line=4,title=tenet::unused-suppression src/d.ts:4 tenet-ignore: no-db
            ::notice file=src/c.ts,title=tenet::file too large to read

            """.ReplaceLineEndings("\n"),
            output.ReplaceLineEndings("\n"));
        Assert.Equal("", error);
    }

    // DECISIONS W4-d T4.5 (4), (9): a file name or message from the repository cannot end the command or start another.
    [Fact]
    public async Task RSec9_Github_EscapesRepositoryText_SoNoCommandCanBeInjected()
    {
        var report = new CheckReport(
            new CheckRunResult([Reported(1, "no-db", "src/a,b:c%.ts", 2, "100% bad\n::error::fake\r\x1b[31mred", RuleMode.Warn)], [], [], ["no-db"]),
            [],
            null);

        var (output, _) = await WriteAsync(new CheckGithubWriter(), report);

        Assert.Equal(
            "::warning file=src/a%2Cb%3Ac%25.ts,line=2,title=tenet::[no-db] 100%25 bad%0A::error::fake\\x0D\\x1B[31mred\n",
            output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task FR10_Text_PrintsTheDeveloperMessageOnStdout_AndTheRestOnStderr()
    {
        var (output, error) = await WriteAsync(new CheckTextWriter(new FailureMessageRenderer()), Full);

        Assert.Equal(
            new FailureMessageRenderer().Render([.. Full.Run.Reported.Select(violation => violation.Item)], FailureAudience.Developer).ReplaceLineEndings("\n"),
            output.ReplaceLineEndings("\n"));
        Assert.Equal(
            """
            tenet: rule file not loaded: bad rule file
            tenet: file too large to read
            unused-suppression src/d.ts:4 tenet-ignore: no-db
            fail no-console: invalid case 1 is not hit
            fail tests/orphan.test.yml: no rule
            tenet check: rule tests: 1 passed, 2 failed.

            """.ReplaceLineEndings("\n"),
            error.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task FR10_Text_NothingBroken_PrintsNothing()
    {
        var (output, error) = await WriteAsync(new CheckTextWriter(new FailureMessageRenderer()), Empty);

        Assert.Equal(("", ""), (output, error));
    }

    [Fact]
    public async Task RSec9_Text_EscapesTerminalControlCharacters()
    {
        var report = new CheckReport(new CheckRunResult([], [new HitFilterNotice("src/a.ts", 2, "bad\x1b[2Jtext")], [], []), [], null);

        var (_, error) = await WriteAsync(new CheckTextWriter(new FailureMessageRenderer()), report);

        Assert.DoesNotContain('\x1b', error);
    }

    private static ReportedViolation Reported(long id, string ruleId, string file, int line, string message, RuleMode mode) =>
        new(new FailureMessageItem(id, ruleId, Redactor.Redact(file), line, Redactor.Redact(message)), mode, null);

    private static async Task<(string Output, string Error)> WriteAsync(ICheckReportWriter writer, CheckReport report)
    {
        using var output = new StringWriter { NewLine = "\n" };
        using var error = new StringWriter { NewLine = "\n" };
        await writer.WriteAsync(report, output, error);
        return (output.ToString(), error.ToString());
    }
}

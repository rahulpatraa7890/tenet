using System.Text.Json;
using Tenet.Checks.Fixes;
using Tenet.Core.Checks;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.Fixes;

// SPEC.md §7.19 step 5 and its details (DECISIONS W4-f T4.15-4; FR-24): per file one guarded read, each rule's fix in
// rule-id order, only on the selected hits' lines, one re-read and compare, one whole-file write; a byte order mark and
// CRLF line ends are kept; a file that cannot be fixed is a failure and nothing is written to it.
public sealed class FileFixerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-fix-repo");
    private static readonly string FilePath = Path.Combine(Root, "src", "a.ts");

    private readonly MemoryFiles files = new();
    private readonly FakeFixes fixes = new();
    private readonly FileFixer fixer;

    public FileFixerTests() => fixer = new FileFixer(files, fixes, Root);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR24_OnlyTheSelectedLines_AreFixed_AndTheFileIsWrittenOnce()
    {
        files.Texts[FilePath] = "db.query()\ndb.query()\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 2)], dryRun: false, Token);

        Assert.Equal(1, result.Value!.Changes);
        Assert.Equal(["no-db"], result.Value.RuleIds);
        Assert.Empty(result.Value.LeftOutRuleIds);
        Assert.Equal([(Root, FilePath, "db.query()\nrepo.query()\n")], files.Writes);
        Assert.All(files.Reads, read => Assert.Equal(FileFixer.MaxFileBytes, read.MaxBytes));
        Assert.Equal(2, files.Reads.Count);
    }

    [Fact]
    public async Task FR24_DryRun_WritesNothing_AndGivesTheChangedLines()
    {
        files.Texts[FilePath] = "ok()\ndb.query()\nok()\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 2)], dryRun: true, Token);

        Assert.Empty(files.Writes);
        var hunk = Assert.Single(result.Value!.Hunks);
        Assert.Equal((2, 2), (hunk.OldStart, hunk.NewStart));
        Assert.Equal(["db.query()"], hunk.OldLines);
        Assert.Equal(["repo.query()"], hunk.NewLines);
    }

    // A fix that adds a line moves the new line numbers of the later changes; unchanged lines are never shown.
    [Fact]
    public async Task FR24_TheChangedLines_FollowEarlierAddedLines()
    {
        files.Texts[FilePath] = "db.query()\nok()\ndb.query()\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo\n  .query()", 1, 3)], dryRun: true, Token);

        Assert.Equal(
            [(1, "db.query()", 1, "repo|  .query()"), (3, "db.query()", 4, "repo|  .query()")],
            result.Value!.Hunks.Select(hunk => (hunk.OldStart, string.Join('|', hunk.OldLines), hunk.NewStart, string.Join('|', hunk.NewLines))));
    }

    [Fact]
    public async Task FR24_AByteOrderMarkAndCrlfLineEnds_AreKept()
    {
        files.Texts[FilePath] = "\uFEFFok()\r\ndb.query()\r\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo\n  .query()", 2)], dryRun: false, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal("\uFEFFok()\r\nrepo\r\n  .query()\r\n", Assert.Single(files.Writes).Text);
        Assert.Equal("ok()\r\ndb.query()\r\n", Assert.Single(fixes.Snippets));
    }

    // Rule-id order: where two rules' replacements overlap, the earlier rule's is made and the later one is left out.
    [Fact]
    public async Task FR24_RulesApplyInRuleIdOrder_AndAnOverlappingLaterReplacementIsLeftOut()
    {
        files.Texts[FilePath] = "db.query()\nlog(1)\n";

        var result = await fixer.FixAsync(
            "src/a.ts",
            [Target("b-log", "log(1)", "logger.info(1)", 2), Target("c-query", "query()", "find()", 1), Target("a-db", "db.query()", "repo.query()", 1)],
            dryRun: false,
            Token);

        Assert.Equal("repo.query()\nlogger.info(1)\n", Assert.Single(files.Writes).Text);
        Assert.Equal(2, result.Value!.Changes);
        Assert.Equal(["a-db", "b-log"], result.Value.RuleIds);
        Assert.Equal(["a-db", "b-log", "c-query"], fixes.Rules);
        Assert.Equal(["c-query"], result.Value.LeftOutRuleIds);
    }

    [Fact]
    public async Task FR24_NoSelectedReplacement_IsNothingToFix()
    {
        files.Texts[FilePath] = "db.query()\nok()\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 2)], dryRun: false, Token);

        Assert.Null(result.Value);
        Assert.Empty(files.Writes);
    }

    // A replacement that leaves the code as it is changes nothing.
    [Fact]
    public async Task FR24_AReplacementEqualToTheCode_IsNotAChange()
    {
        files.Texts[FilePath] = "db.query()\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "db.query()", 1)], dryRun: false, Token);

        Assert.Null(result.Value);
        Assert.Empty(files.Writes);
    }

    // The file is read again just before the write; a file that changed meanwhile is left alone.
    [Fact]
    public async Task FR24_AFileThatChangedWhileFixing_IsNotWritten()
    {
        files.Texts[FilePath] = "db.query()\n";
        files.SecondRead = "db.query()\nnew();\n";

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 1)], dryRun: false, Token);

        Assert.Equal("changed while fixing", result.Error.Message);
        Assert.Empty(files.Writes);
    }

    [Fact]
    public async Task FR24_AFileTheGuardRefuses_IsAFailure_AndNotWritten()
    {
        files.Failures[FilePath] = new Error(ErrorCode.FileNotEditable, "src/a.ts was not changed: it is not UTF-8 text.");

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 1)], dryRun: false, Token);

        Assert.Equal("src/a.ts was not changed: it is not UTF-8 text.", result.Error.Message);
        Assert.Empty(files.Writes);
        Assert.Empty(fixes.Rules);
    }

    [Fact]
    public async Task FR24_AFileThatIsGone_IsAFailure()
    {
        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 1)], dryRun: false, Token);

        Assert.False(result.IsSuccess);
        Assert.Empty(files.Writes);
    }

    // A fix the engine rejects, or an engine failure, fails the file and names the rule; the file is not written.
    [Fact]
    public async Task FR24_AFixTheEngineRejects_FailsTheFile()
    {
        files.Texts[FilePath] = "db.query()\n";
        fixes.Failure = new Error(ErrorCode.RuleInvalid, "exit 8");

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 1)], dryRun: false, Token);

        Assert.Equal("the check engine does not accept the fix of rule no-db", result.Error.Message);
        Assert.Empty(files.Writes);
    }

    [Fact]
    public async Task FR24_AWriteFailure_FailsTheFile()
    {
        files.Texts[FilePath] = "db.query()\n";
        files.WriteFailure = new Error(ErrorCode.PathIsLink, "a link");

        var result = await fixer.FixAsync("src/a.ts", [Target("no-db", "db.query()", "repo.query()", 1)], dryRun: false, Token);

        Assert.Equal("a link", result.Error.Message);
    }

    private static FixTarget Target(string ruleId, string pattern, string fix, params int[] lines)
    {
        using var rule = JsonDocument.Parse("\"" + pattern + "\"");
        return new FixTarget(new RuleCheck(ruleId, "typescript", ["src/**/*.ts"], rule.RootElement.Clone()), fix, lines.ToHashSet());
    }

    /// <summary>Files held in memory by full path; records every read and write.</summary>
    private sealed class MemoryFiles : IGuardedFiles
    {
        public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, Error> Failures { get; } = new(StringComparer.Ordinal);

        public string? SecondRead { get; set; }

        public Error? WriteFailure { get; set; }

        public List<(string BaseFolder, string Path, int MaxBytes)> Reads { get; } = [];

        public List<(string BaseFolder, string Path, string Text)> Writes { get; } = [];

        public Result<string?> ReadText(string baseFolder, string path, int maxBytes)
        {
            Reads.Add((baseFolder, path, maxBytes));
            if (Failures.TryGetValue(path, out var failure))
            {
                return Result<string?>.Failure(failure);
            }

            return Result<string?>.Success(Reads.Count > 1 && SecondRead is { } changed ? changed : Texts.GetValueOrDefault(path));
        }

        public Result WriteText(string baseFolder, string path, string text, bool executable)
        {
            if (WriteFailure is { } failure)
            {
                return Result.Failure(failure);
            }

            Writes.Add((baseFolder, path, text));
            return Result.Success();
        }

        public Result CreateText(string baseFolder, string path, string text) => throw new NotSupportedException("tenet fix never creates a file");
    }

    /// <summary>Replaces each occurrence of the rule's text (its JSON string) with the fix, giving UTF-8 byte ranges.</summary>
    private sealed class FakeFixes : IFixApplier
    {
        public Error? Failure { get; set; }

        public List<string> Rules { get; } = [];

        public List<string> Snippets { get; } = [];

        public Task<Result<string>> ApplyToSnippetAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken) =>
            throw new NotSupportedException("tenet fix splices the replacements itself");

        public Task<Result<IReadOnlyList<FixReplacement>>> FindReplacementsAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken)
        {
            Rules.Add(rule.RuleId);
            Snippets.Add(snippet);
            if (Failure is { } failure)
            {
                return Task.FromResult(Result<IReadOnlyList<FixReplacement>>.Failure(failure));
            }

            var needle = rule.Rule.GetString()!;
            var found = new List<FixReplacement>();
            for (var at = snippet.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = snippet.IndexOf(needle, at + 1, StringComparison.Ordinal))
            {
                var start = System.Text.Encoding.UTF8.GetByteCount(snippet[..at]);
                found.Add(new FixReplacement(start, start + System.Text.Encoding.UTF8.GetByteCount(needle), fix));
            }

            return Task.FromResult(Result<IReadOnlyList<FixReplacement>>.Success(found));
        }
    }
}

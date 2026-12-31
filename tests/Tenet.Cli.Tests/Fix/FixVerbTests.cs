using System.Text.RegularExpressions;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Doctor;
using Tenet.Cli.Tests.Init;
using Tenet.Cli.Tests.RuleFiles;
using Tenet.Core.Capture;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Fix;

/// <summary>
/// <c>tenet fix</c> through the CLI's composition root with real git and the pinned ast-grep (SPEC.md §2, §7.19; FR-24;
/// DECISIONS W4-f T4.15-3 … T4.15-5): which hits are fixed, the file writes, <c>--dry-run</c>, the output and one test per
/// exit code; and that no hook and no CI run ever changes a file.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class FixVerbTests : IDisposable
{
    private const string File1 = "src/routes/a.ts";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;
    private readonly string outside = Directory.CreateTempSubdirectory("tenet-tests-outside-").FullName;
    private readonly List<string> links = [];

    public FixVerbTests() => WriteRule("no-db", "warn");

    public void Dispose()
    {
        // A link goes first, so deleting the repository never walks into its target.
        foreach (var link in links)
        {
            Directory.Delete(link);
        }

        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
        Directory.Delete(outside, recursive: true);
    }

    // Without --files, only the lines changed against HEAD are fixed, as tenet check --changed finds them.
    [Fact]
    public void FR24_Fix_FixesTheChangedLines_AndPrintsOneLinePerFile()
    {
        Commit(File1, "db.old(1);\n");
        Write(File1, "db.old(1);\ndb.query(2);\n");

        var (exitCode, stdout, stderr) = Fix();

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Equal("db.old(1);\nrepo.query(2);\n", Read(File1));
        Assert.Equal("fixed src/routes/a.ts: 1 change(s) (no-db)\ntenet: fix: 1 file(s) changed.\n", stdout);
        Assert.Equal("", stderr);
    }

    [Fact]
    public void FR24_DryRun_PrintsAUnifiedDiff_AndWritesNothing()
    {
        Commit(File1, "db.old(1);\n");
        Write(File1, "db.old(1);\ndb.query(2);\n");

        var (exitCode, stdout, _) = Fix("--dry-run");

        Assert.Equal(0, exitCode);
        Assert.Equal("db.old(1);\ndb.query(2);\n", Read(File1));
        Assert.Equal("--- a/src/routes/a.ts\n+++ b/src/routes/a.ts\n@@ -2 +2 @@\n-db.query(2);\n+repo.query(2);\n", stdout);
    }

    // With --files, the whole named file is fixed: naming it is the developer's intent (DECISIONS W4-f T4.15-3).
    [Fact]
    public void FR24_Files_FixesTheWholeNamedFile()
    {
        Commit(File1, "db.old(1);\n");
        Commit("src/routes/b.ts", "db.other(1);\n");

        var (exitCode, stdout, stderr) = Fix("--files", File1);

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Equal("repo.old(1);\n", Read(File1));
        Assert.Equal("db.other(1);\n", Read("src/routes/b.ts"));
    }

    [Fact]
    public void FR24_NothingToFix_SaysSo_ExitZero()
    {
        Write(File1, "ok();\n");

        Assert.Equal((0, "tenet: fix: nothing to fix.\n", ""), Fix());
    }

    // Only warn and block rules are fixed; shadow and off rules are not.
    [Theory]
    [InlineData("shadow")]
    [InlineData("off")]
    public void FR24_ARuleThatIsNotWarnOrBlock_IsNotFixed(string mode)
    {
        WriteRule("no-db", mode);
        Write(File1, "db.query(1);\n");

        Assert.Equal((0, "tenet: fix: nothing to fix.\n", ""), Fix());
        Assert.Equal("db.query(1);\n", Read(File1));
    }

    // A tenet-ignore comment is honoured: the hit it suppresses is not fixed.
    [Fact]
    public void FR24_ASuppressedHit_IsNotFixed()
    {
        Write(File1, "// tenet-ignore: no-db legacy\ndb.query(1);\ndb.query(2);\n");

        var (exitCode, _, _) = Fix();

        Assert.Equal(0, exitCode);
        Assert.Equal("// tenet-ignore: no-db legacy\ndb.query(1);\nrepo.query(2);\n", Read(File1));
    }

    // A hit a developer marked as a false alarm is not fixed.
    [Fact]
    public void FR24_AHitMarkedWrong_IsNotFixed()
    {
        Write(File1, "db.query(1);\n");
        var (_, checkOutput, _) = Run("check");
        var id = FalseAlarmId().Match(checkOutput).Groups[1].Value;
        Assert.Equal(0, Run("wrong", id, "--reason", "mismatch").ExitCode);

        Assert.Equal((0, "tenet: fix: nothing to fix.\n", ""), Fix());
        Assert.Equal("db.query(1);\n", Read(File1));
    }

    // Hits found by tenet fix are not stored as violations.
    [Fact]
    public async Task FR24_Fix_StoresNoViolation()
    {
        Write(File1, "db.query(1);\n");

        Fix("--dry-run");
        Fix();

        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM violations"));
    }

    // --rule narrows the fix to one rule; an unknown id is a usage error and nothing is written.
    [Fact]
    public void FR24_Rule_FixesOnlyThatRule()
    {
        WriteRule("other", "warn", "db.query($$$ARGS)", "store.query($$$ARGS)");
        Write(File1, "db.query(1);\n");

        var (exitCode, stdout, _) = Fix("--rule", "other");

        Assert.Equal(0, exitCode);
        Assert.Equal("store.query(1);\n", Read(File1));
        Assert.Contains("(other)", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void FR24_AnUnknownRule_ExitTwo_AndWritesNothing()
    {
        Write(File1, "db.query(1);\n");

        var (exitCode, stdout, stderr) = Fix("--rule", "no-such-rule");

        Assert.Equal(2, exitCode);
        Assert.Equal("", stdout);
        Assert.Contains("unknown rule id no-such-rule", stderr, StringComparison.Ordinal);
        Assert.Equal("db.query(1);\n", Read(File1));
    }

    // A --files path outside the repository, or through a link, is skipped with a warning; the target is never written.
    [Fact]
    public void FR24_AFileOutsideTheRepositoryOrThroughALink_IsSkippedWithAWarning()
    {
        File.WriteAllText(Path.Combine(outside, "a.ts"), "db.query(1);\n");
        Directory.CreateDirectory(Path.Combine(repository.Root, "src", "routes"));
        var linked = Path.Combine(repository.Root, "src", "routes", "linked");
        TestLinks.Directory(linked, outside);
        links.Add(linked);

        var (exitCode, stdout, stderr) = Fix("--files", "src/routes/linked/a.ts", Path.Combine(outside, "a.ts"));

        Assert.Equal(0, exitCode);
        Assert.Equal("tenet: fix: nothing to fix.\n", stdout);
        Assert.Equal(2, stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(line => line.StartsWith("tenet: fix: skipped --files ", StringComparison.Ordinal)));
        Assert.Equal("db.query(1);\n", File.ReadAllText(Path.Combine(outside, "a.ts")));
    }

    // A later rule's replacement that overlaps one already kept is left out with a notice naming the file and the rule, so
    // the developer knows to run tenet fix again; the exit code is not changed (owner, 2026-12-18, DECISIONS T4.15-a2).
    [Fact]
    public void FR24_AnOverlappingLaterFix_IsLeftOutWithANotice_ExitZero()
    {
        WriteRule("other", "warn", "db.query($$$ARGS)", "store.query($$$ARGS)");
        Write(File1, "db.query(1);\n");

        var (exitCode, stdout, stderr) = Fix();

        Assert.Equal(0, exitCode);
        Assert.Equal("repo.query(1);\n", Read(File1));
        Assert.Equal("fixed src/routes/a.ts: 1 change(s) (no-db)\ntenet: fix: 1 file(s) changed.\n", stdout);
        Assert.Equal(
            "tenet: fix: src/routes/a.ts: a fix of rule other overlaps another fix and was left out; run tenet fix again\n",
            stderr);
    }

    // End to end with the real ast-grep: CRLF line ends are kept, also in the lines a fix adds.
    [Fact]
    public void FR24_ACrlfFile_KeepsItsLineEnds()
    {
        WriteRule("no-db", "warn", fix: "\"repo\\n  .$METHOD($$$ARGS)\"");
        Write(File1, "ok();\r\ndb.query(2);\r\n");

        var (exitCode, stdout, stderr) = Fix("--files", File1);

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Equal("ok();\r\nrepo\r\n  .query(2);\r\n", Read(File1));
    }

    // End to end with the real ast-grep: a byte order mark is kept and the code after it is fixed.
    [Fact]
    public void FR24_AFileWithAByteOrderMark_KeepsIt()
    {
        var path = Path.Combine(repository.Root, "src", "routes", "a.ts");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. "db.query(1);\n"u8]);

        var (exitCode, stdout, stderr) = Fix("--files", File1);

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Equal<byte>([0xEF, 0xBB, 0xBF, .. "repo.query(1);\n"u8], File.ReadAllBytes(path));
    }

    // A changed file that is itself a symbolic link is never fixed: neither the link nor its target outside the repository
    // is written (SPEC.md §7.19 step 5; R-SEC-17).
    [Fact]
    public void FR24_AChangedFileThatIsALink_IsNotFixed()
    {
        var target = Path.Combine(outside, "a.ts");
        File.WriteAllText(target, "db.query(1);\n");
        var link = Path.Combine(repository.Root, "src", "routes", "link.ts");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        TestLinks.File(link, target);
        Write(File1, "ok();\n");

        var (exitCode, stdout, stderr) = Fix();

        Assert.True(exitCode == 0, stdout + stderr);
        Assert.Equal("tenet: fix: nothing to fix.\n", stdout);
        Assert.Equal("db.query(1);\n", File.ReadAllText(target));
        Assert.NotNull(new FileInfo(link).LinkTarget);
    }

    // A file that cannot be fixed (here: over the 1 MiB read limit) is reported and exit 1; the other files are still
    // written and it is left as it was.
    [Fact]
    public void FR24_AFileThatCannotBeFixed_ExitOne_AndTheOthersAreStillWritten()
    {
        Write(File1, "db.query(1);\n");
        var large = "db.query(2);\n" + string.Concat(Enumerable.Repeat("// padding line\n", 70_000));
        Write("src/routes/bad.ts", large);

        var (exitCode, stdout, stderr) = Fix();

        Assert.True(exitCode == 1, stdout + stderr);
        Assert.Equal("repo.query(1);\n", Read(File1));
        Assert.Contains("tenet: fix: could not fix src/routes/bad.ts:", stderr, StringComparison.Ordinal);
        Assert.Contains("fixed src/routes/a.ts: 1 change(s) (no-db)", stdout, StringComparison.Ordinal);
        Assert.Equal(large, Read("src/routes/bad.ts"));
    }

    [Fact]
    public void FR24_NoTenetFolder_ExitTwo()
    {
        Directory.Delete(Path.Combine(repository.Root, ".tenet"), recursive: true);

        Assert.Equal(2, Fix().ExitCode);
    }

    // A rule file that does not load is reported as a config error; the other rules are still used.
    [Fact]
    public void FR24_ARuleFileThatDoesNotLoad_ExitTwo_TheOtherRulesStillFix()
    {
        Write(".tenet/rules/broken.yml", "id: broken\n");
        Write(File1, "db.query(1);\n");

        var (exitCode, _, stderr) = Fix();

        Assert.Equal(2, exitCode);
        Assert.Contains("rule file not loaded", stderr, StringComparison.Ordinal);
        Assert.Equal("repo.query(1);\n", Read(File1));
    }

    // ast-grep that cannot be started is an internal failure, and nothing is written.
    [Fact]
    public void FR24_TheCheckEngineCannotRun_ExitThree()
    {
        Write(File1, "db.query(1);\n");
        var missing = new Tenet.Checks.AstGrep.AstGrepPaths(Path.Combine(outside, "no-ast-grep"), DoctorRun.PinnedAstGrep.Config);

        var (exitCode, _, _) = Run(missing, "fix");

        Assert.Equal(3, exitCode);
        Assert.Equal("db.query(1);\n", Read(File1));
    }

    // FR-24: no hook and no CI run ever applies a fix. Every hook event and every check mode runs on a repository whose
    // block rule has a fix and is broken in the last commit, in the index and in the working tree; no file changes.
    [Fact]
    public void FR24_NoHookOrCheckOrCiRun_ChangesAFile()
    {
        WriteRule("no-db", "block");
        Commit(File1, "db.old(1);\n");
        Commit("src/routes/b.ts", "db.query(1);\n");
        Write("src/routes/c.ts", "db.query(2);\n");
        repository.Git("add", "--", "src/routes/c.ts");
        Write(File1, "db.old(1);\ndb.query(3);\n");
        var before = Snapshot();

        Assert.Equal(1, Run("check", "--ci").ExitCode);
        Run("check");
        Run("check", "--staged");
        Run("check", "--all");
        repository.Hook("claude-code", "session-start", repository.FixturePayload("SessionStart.json"));
        repository.Hook("claude-code", "post-tool-use", repository.FixturePayload("PostToolUse.json", payload =>
        {
            payload["tool_name"] = "Edit";
            payload["tool_input"] = new System.Text.Json.Nodes.JsonObject { ["file_path"] = Path.Combine(repository.Root, "src", "routes", "a.ts") };
        }));
        repository.Hook("claude-code", "stop", repository.FixturePayload("Stop.json"));
        repository.Hook("git", "pre-commit", []);
        repository.Hook("git", "post-commit", []);

        Assert.Equal(before, Snapshot());
    }

    // Every file of the working tree but git's own, the database, the logs and the handoff, which the hooks write
    // (SPEC.md §7.10), with its bytes.
    private Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(repository.Root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(repository.Root, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal)
                && !path.StartsWith(".tenet/tenet.db", StringComparison.Ordinal)
                && !path.StartsWith(".tenet/logs/", StringComparison.Ordinal)
                && path != ".tenet/HANDOFF.md")
            .ToDictionary(path => path, path => Convert.ToHexString(File.ReadAllBytes(Path.Combine(repository.Root, path))), StringComparer.Ordinal);

    [GeneratedRegex(@"False alarm\? tenet wrong (\d+) ")]
    private static partial Regex FalseAlarmId();

    private void WriteRule(string id, string mode, string pattern = "db.$METHOD($$$ARGS)", string fix = "repo.$METHOD($$$ARGS)") =>
        Write($".tenet/rules/{id}.yml", YamlRuleFileStoreTests.RuleText(id)
            .Replace("mode: warn", "mode: " + mode, StringComparison.Ordinal)
            .Replace("    pattern: db.$METHOD($$$)\n", $"    pattern: {pattern}\n  fix: {fix}\n", StringComparison.Ordinal));

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(repository.Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string Read(string relativePath) => File.ReadAllText(Path.Combine(repository.Root, relativePath));

    private void Commit(string relativePath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repository.Root, relativePath))!);
        repository.Commit(relativePath, content, "change " + relativePath);
    }

    private (int ExitCode, string Stdout, string Stderr) Fix(params string[] options) => Run(["fix", .. options]);

    private (int ExitCode, string Stdout, string Stderr) Run(params string[] arguments) => Run(DoctorRun.PinnedAstGrep, arguments);

    private (int ExitCode, string Stdout, string Stderr) Run(Tenet.Checks.AstGrep.AstGrepPaths astGrep, params string[] arguments)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null)) { AstGrep = astGrep };
        var exitCode = CompositionRoot.Run(arguments, environment);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }
}

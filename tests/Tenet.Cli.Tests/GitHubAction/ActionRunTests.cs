using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.RuleFiles;

namespace Tenet.Cli.Tests.GitHubAction;

/// <summary>
/// The GitHub Action's steps, run by bash as on a runner (SPEC.md §7.23; DECISIONS T4.5-1, T4.11-1 … T4.11-4): the check
/// with a locally built archive, the download half against a fake release folder, and every fail-closed path.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ActionRunTests : IDisposable
{
    private const string Releases = "https://github.com/rahulpatraa7890/tenet/releases/download/v0.1.0/";
    private const string AnyHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly ActionRun run = new();

    public void Dispose()
    {
        run.Dispose();
        repository.Dispose();
    }

    [Fact]
    public void FR10_ABlockViolationInTheLastCommit_FailsTheAction_WithAnAnnotation()
    {
        CommitARule("block");
        CommitCode("db.query(1);\n");

        var (exitCode, output) = run.Run(repository.Root, tenetPath: run.PackBuild(run.RunnerTemp));

        Assert.True(exitCode == 1, output);
        Assert.Contains("::error file=src/routes/a.ts,line=1,title=tenet::[no-db]", output, StringComparison.Ordinal);
        Assert.Empty(run.Downloads);
    }

    [Fact]
    public void FR10_AVersion_IsDownloaded_CheckedAgainstItsChecksum_AndRun()
    {
        CommitARule("block");
        CommitCode("ok();\n");
        run.WriteChecksums((AnyHash, "tenet-0.1.0-other.zip"), (ActionRun.Hash(run.PackBuild(run.Release)), run.ArchiveFile));

        var (exitCode, output) = run.Run(repository.Root, ActionRun.Version);

        Assert.True(exitCode == 0, output);
        Assert.Equal([Releases + "SHA256SUMS", Releases + run.ArchiveFile], run.Downloads);
    }

    [Fact]
    public void RDep_AnArchiveThatDoesNotMatchItsChecksum_IsNeverUnpacked_ExitThree()
    {
        run.PackOnly(run.Release, "tenet");
        run.WriteChecksums((AnyHash, run.ArchiveFile));

        AssertFails(3, "does not match its published SHA-256", run.Run(repository.Root, ActionRun.Version));
        Assert.Empty(Directory.EnumerateDirectories(run.RunnerTemp, run.ArchiveName, SearchOption.AllDirectories));
    }

    [Fact]
    public void RDep_AnArchiveTheChecksumFileDoesNotList_IsNotDownloaded_ExitThree()
    {
        run.PackOnly(run.Release, "tenet");
        run.WriteChecksums((AnyHash, "x" + run.ArchiveFile));

        AssertFails(3, "SHA256SUMS", run.Run(repository.Root, ActionRun.Version));
        Assert.Equal([Releases + "SHA256SUMS"], run.Downloads);
    }

    [Fact]
    public void RDep_AnArchiveListedTwice_ExitThree()
    {
        var hash = ActionRun.Hash(run.PackOnly(run.Release, "tenet"));
        run.WriteChecksums((hash, run.ArchiveFile), (AnyHash, run.ArchiveFile));

        AssertFails(3, "SHA256SUMS", run.Run(repository.Root, ActionRun.Version));
    }

    [Fact]
    public void AReleaseWithNoChecksumFile_ExitThree()
    {
        run.PackOnly(run.Release, "tenet");

        AssertFails(3, "could not download SHA256SUMS", run.Run(repository.Root, ActionRun.Version));
    }

    // A stalled connection must not hold the job until GitHub's own limit of hours; curl then fails, which is exit 3.
    [Fact]
    public void EveryDownload_HasATimeLimit()
    {
        run.WriteChecksums((AnyHash, run.ArchiveFile));

        AssertFails(3, "could not download " + run.ArchiveFile, run.Run(repository.Root, ActionRun.Version));
        Assert.Equal(2, run.CurlCalls.Count);
        Assert.All(run.CurlCalls, call => Assert.Contains(" --connect-timeout 30 --max-time 300 --retry 3 --retry-max-time 300 ", call, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Linux", "X64", "ldd (GNU libc) 2.35", "linux-x64.tar.gz")]
    [InlineData("Linux", "ARM64", "ldd (GNU libc) 2.35", "linux-arm64.tar.gz")]
    [InlineData("Linux", "X64", "musl libc (x86_64)", "linux-musl-x64.tar.gz")]
    [InlineData("Linux", "ARM64", "musl libc (aarch64)", "linux-musl-arm64.tar.gz")]
    [InlineData("macOS", "X64", "", "osx-x64.tar.gz")]
    [InlineData("macOS", "ARM64", "", "osx-arm64.tar.gz")]
    [InlineData("Windows", "X64", "", "win-x64.zip")]
    [InlineData("Windows", "ARM64", "", "win-arm64.zip")]
    public void EachRunner_AsksForItsOwnArchive_AndAMissingOne_ExitThree(string os, string arch, string libc, string expected)
    {
        using var other = new ActionRun { RunnerOs = os, RunnerArch = arch, Libc = libc };
        other.WriteChecksums((AnyHash, "tenet-0.1.0-" + expected));

        AssertFails(3, "could not download tenet-0.1.0-" + expected, other.Run(repository.Root, ActionRun.Version));
        Assert.Equal(Releases + "tenet-0.1.0-" + expected, other.Downloads[^1]);
    }

    [Theory]
    [InlineData("Linux", "X86")]
    [InlineData("Plan9", "X64")]
    public void ARunnerWithNoArchive_ExitThree(string os, string arch)
    {
        using var other = new ActionRun { RunnerOs = os, RunnerArch = arch };

        AssertFails(3, "no Tenet archive for this runner", other.Run(repository.Root, ActionRun.Version));
        Assert.Empty(other.Downloads);
    }

    // The input is data: a value that is not a plain version is refused, not echoed, and never run.
    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v0.1.0")]
    [InlineData("0.1")]
    [InlineData("0.1.0/../../other")]
    [InlineData("0.1.0\n::notice::injected")]
    [InlineData("$(touch injected)")]
    [InlineData("0.1.0\"; touch injected; \"")]
    public void RSec9_AVersionThatIsNotAVersion_IsRefused_ExitTwo(string version)
    {
        var (exitCode, output) = run.Run(repository.Root, version);

        AssertFails(2, "version", (exitCode, output));
        Assert.DoesNotContain("injected", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(repository.Root, "injected")));
        Assert.Empty(run.Downloads);
    }

    [Fact]
    public void BothInputs_ExitTwo() =>
        AssertFails(2, "not both", run.Run(repository.Root, ActionRun.Version, run.PackOnly(run.RunnerTemp, "tenet")));

    [Fact]
    public void ATenetPathThatIsNotAnArchive_ExitTwo() =>
        AssertFails(2, "tenet-path", run.Run(repository.Root, tenetPath: Path.Combine(run.RunnerTemp, run.ArchiveFile)));

    // A path that looks like an option stays a path: the normal annotation, not a tool's own usage error.
    [Theory]
    [InlineData("-tenet-0.1.0-linux-x64.tar.gz")]
    [InlineData("--help")]
    public void ATenetPathThatStartsWithADash_ExitTwo(string path) =>
        AssertFails(2, "tenet-path", run.Run(repository.Root, tenetPath: path));

    // Exit 1 means a violation (SPEC.md §4), so a tool that fails unexpectedly must not end the step with it.
    [Fact]
    public void AnUnexpectedFailure_ExitThree()
    {
        Directory.Delete(run.RunnerTemp);

        AssertFails(3, "stopped unexpectedly", run.Run(repository.Root, ActionRun.Version));
    }

    [Fact]
    public void AnArchiveWithoutTenet_ExitThree() =>
        AssertFails(3, "holds no tenet", run.Run(repository.Root, tenetPath: run.PackOnly(run.RunnerTemp, "README.md")));

    // T4.11-3: told before anything is downloaded, and nothing is fetched.
    [Fact]
    public void AShallowClone_FailsEarly_AskingForFetchDepth2_ExitThree()
    {
        CommitCode("ok();\n");
        using var clone = CaptureRepository.Create(config: null, withCommit: false);
        Directory.Delete(Path.Combine(clone.Root, ".git"), recursive: true);
        clone.Git("clone", "--quiet", "--depth=1", "--no-local", "file://" + repository.Root.Replace('\\', '/'), ".");

        AssertFails(3, "CI checkout is shallow; fetch at least 2 commits (fetch-depth: 2)", run.Run(clone.Root, ActionRun.Version));
        Assert.Empty(run.Downloads);
        Assert.Equal("1", clone.Git("rev-list", "--count", "HEAD").Trim());
    }

    // A shallow clone that has HEAD^1 (fetch-depth: 2) and a real root commit both go on to the next step.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShallowCloneOfTwoCommits_AndARootCommit_AreNotRefused(bool shallow)
    {
        using var clone = CaptureRepository.Create(config: null, withCommit: false);
        if (shallow)
        {
            CommitCode("ok();\n");
            CommitCode("fine();\n");
            Directory.Delete(Path.Combine(clone.Root, ".git"), recursive: true);
            clone.Git("clone", "--quiet", "--depth=2", "--no-local", "file://" + repository.Root.Replace('\\', '/'), ".");
        }

        AssertFails(3, "could not download SHA256SUMS", run.Run(shallow ? clone.Root : repository.Root, ActionRun.Version));
    }

    [Fact]
    public void AFolderThatIsNoGitRepository_ExitThree()
    {
        AssertFails(3, "actions/checkout", run.Run(run.RunnerTemp, ActionRun.Version));
        Assert.Empty(run.Downloads);
    }

    private static void AssertFails(int expected, string message, (int ExitCode, string Output) actual)
    {
        Assert.True(actual.ExitCode == expected, $"exit {actual.ExitCode}: {actual.Output}");
        Assert.Contains("::error title=tenet::", actual.Output, StringComparison.Ordinal);
        Assert.Contains(message, actual.Output, StringComparison.Ordinal);
    }

    private void CommitARule(string mode)
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet", "rules", "tests"));
        repository.Commit(
            ".tenet/rules/no-db.yml",
            YamlRuleFileStoreTests.RuleText("no-db").Replace("mode: warn", "mode: " + mode, StringComparison.Ordinal),
            "add a rule");
        repository.Commit(".tenet/rules/tests/no-db.test.yml", RuleTestFileStoreTests.TestText("no-db"), "add its test");
    }

    private void CommitCode(string content)
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, "src", "routes"));
        repository.Commit("src/routes/a.ts", content, "change a route");
    }
}

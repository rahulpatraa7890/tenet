using System.Text;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// What GitClient asks the process runner to run, checked without git (SPEC.md §7.13, R-SEC-10).
public sealed class GitClientCommandLineTests
{
    private const string Sha1EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string Sha256EmptyTree = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    // A log answer with one commit, so that LogAsync also runs its patch-id commands.
    private const string OneCommitLog =
        "\0" + "0123456789abcdef0123456789abcdef01234567\0" + "2026-11-25T10:00:00+00:00\0" + "Ann\0" + "msg\n\0" + "\nf.txt\0";

    // git config -z --list: "<key>\n<value>\0" per entry. Two filter drivers, one with a dot in its name.
    private const string TwoFilters = "filter.evil.clean\n/x/clean.sh\0filter.a.b.process\n/x/process.sh\0";

    private static readonly string[] Subcommands = ["config", "log", "show", "diff", "patch-id", "rev-parse", "ls-files"];

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-command-line-root");

    public static TheoryData<string> Operations => ["log", "show", "diff", "staged diff"];

    // Every operation, including those that produce no diff.
    public static TheoryData<string> AllOperations => ["log", "show", "diff", "staged diff", "hooks location", "has head", "index entries", "user name"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task FR19_EveryCall_StartsWithTheSafeGlobalOptions(string operation)
    {
        var runner = Scripted(TwoFilters);

        await RunAsync(runner, operation);

        Assert.NotEmpty(runner.Requests);
        Assert.All(runner.Requests, request =>
        {
            Assert.Equal(GitLocators.FixedPath, request.FileName);
            Assert.Equal(
                ["-C", Root, "--no-lazy-fetch", "--work-tree=" + Root, "-c", "core.fsmonitor=false",
                 "-c", "core.pager=cat", "-c", "core.attributesFile=/dev/null"],
                request.Arguments.Take(10));
        });
    }

    // The filter drivers are listed first, by a call that itself carries the safe options. The whole config is listed,
    // with no regex: in a UTF-8 locale git's regex does not match a key holding a byte that is not UTF-8 (on macOS not
    // even a literal prefix), so such a driver would not be listed and would not be blanked (SPEC.md §7.13).
    [Fact]
    public async Task FR19_FilterDrivers_AreListedFirstWithGitConfig()
    {
        var runner = Scripted(TwoFilters);

        await Client(runner).DiffAsync(1 << 24, Token);

        var first = runner.Requests[0];
        Assert.Equal("config", Subcommand(first));
        Assert.Equal(
            ["-z", "--list"],
            After(first, "config"));
    }

    [Theory]
    [MemberData(nameof(AllOperations))]
    public async Task FR19_EveryCall_BlanksEveryFilterDriverOfTheRepository(string operation)
    {
        var runner = Scripted(TwoFilters);

        await RunAsync(runner, operation);

        var calls = runner.Requests.Where(r => After(r, "config") is not ["-z", "--list"]).ToList();
        Assert.NotEmpty(calls);
        Assert.All(calls, request =>
        {
            var global = BeforeSubcommand(request);
            foreach (var name in new[] { "evil", "a.b" })
            {
                foreach (var command in new[] { "clean", "process", "smudge" })
                {
                    Assert.Contains($"filter.{name}.{command}=", global);
                }
            }
        });
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_EveryDiffProducingCall_HasTheSafeDiffOptions(string operation)
    {
        var runner = Scripted(TwoFilters);

        await RunAsync(runner, operation);

        var diffProducing = runner.Requests.Where(r => Subcommand(r) is "log" or "show" or "diff").ToList();
        Assert.NotEmpty(diffProducing);
        Assert.All(diffProducing, request =>
        {
            Assert.Contains("--attr-source=" + Sha1EmptyTree, BeforeSubcommand(request));
            var options = After(request, Subcommand(request));
            foreach (var option in new[]
                     {
                         "--no-ext-diff", "--no-textconv", "--no-color", "--src-prefix=a/", "--dst-prefix=b/",
                         "--no-renames", "--diff-algorithm=myers",
                     })
            {
                Assert.Contains(option, options);
            }
        });
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_Sha256Repository_UsesTheSha256EmptyTree(string operation)
    {
        var runner = Scripted("extensions.objectformat\nsha256\0");

        await RunAsync(runner, operation);

        var diffProducing = runner.Requests.Where(r => Subcommand(r) is "log" or "show" or "diff").ToList();
        Assert.NotEmpty(diffProducing);
        Assert.All(diffProducing, request => Assert.Contains("--attr-source=" + Sha256EmptyTree, BeforeSubcommand(request)));
    }

    [Theory]
    [InlineData("diff")]
    [InlineData("staged diff")]
    public async Task FR19_Diffs_IgnoreSubmodules(string operation)
    {
        var runner = Scripted(string.Empty);

        await RunAsync(runner, operation);

        var diff = Assert.Single(runner.Requests, r => Subcommand(r) == "diff");
        Assert.Contains("--ignore-submodules=all", After(diff, "diff"));
    }

    [Theory]
    [InlineData("log")]
    [InlineData("show")]
    public async Task FR19_LogAndShow_ShortSubmodulesNoSignaturesUtf8(string operation)
    {
        var runner = Scripted(string.Empty);

        await RunAsync(runner, operation);

        var calls = runner.Requests.Where(r => Subcommand(r) == operation).ToList();
        Assert.NotEmpty(calls);
        Assert.All(calls, request =>
        {
            var options = After(request, operation);
            Assert.Contains("--submodule=short", options);
            Assert.Contains("--no-show-signature", options);
            Assert.Contains("--encoding=UTF-8", options);
        });
    }

    // Patch ids: three lines of context whatever diff.context says, and git's raw bytes, never re-encoded.
    [Fact]
    public async Task Log_PatchIdsComeFromTheRawBytesOfLogPWithThreeLinesOfContext()
    {
        byte[] patchBytes = [.. "commit 0123456789abcdef0123456789abcdef01234567\n+caf"u8, 0xE9, (byte)'\n'];
        var runner = new RecordingProcessRunner(request =>
            After(request, "log").Contains("-p")
                ? Result<ProcessOutput>.Success(
                    new ProcessOutput(0, Encoding.UTF8.GetString(patchBytes), "") { StandardOutputBytes = patchBytes })
                :Answer(Subcommand(request) == "config" ? string.Empty : OneCommitLog));

        await Client(runner).LogAsync("HEAD", 5, Token);

        var patch = Assert.Single(runner.Requests, r => Subcommand(r) == "log" && After(r, "log").Contains("-p"));
        Assert.Contains("-U3", After(patch, "log"));
        var patchId = Assert.Single(runner.Requests, r => Subcommand(r) == "patch-id");
        Assert.Equal(["--stable"], After(patchId, "patch-id"));
        Assert.Equal(patchBytes, patchId.StandardInput);
    }

    // SPEC.md §7.18 (owner decision P2-12 (c)): the history bound is an absolute UTC instant, never one of git's relative
    // dates (which read the machine clock), and both the metadata and the patch log use it, with no count cap.
    [Fact]
    public async Task FR23_LogSince_PassesTheAbsoluteUtcInstant_ToBothLogs()
    {
        var runner = Scripted(string.Empty);
        var since = new DateTimeOffset(2026, 11, 10, 14, 30, 5, TimeSpan.FromHours(5));

        await Client(runner).LogAsync("HEAD", since, Token);

        var logs = runner.Requests.Where(r => Subcommand(r) == "log").ToList();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, request =>
        {
            var arguments = After(request, "log");
            Assert.Contains("--since=2026-11-10T09:30:05Z", arguments);
            Assert.DoesNotContain(arguments, a => a.StartsWith("--max-count", StringComparison.Ordinal));
            Assert.True(arguments.IndexOf("--since=2026-11-10T09:30:05Z") < arguments.IndexOf("--end-of-options"));
        });
    }

    // A revision is data: after --end-of-options git never reads it as an option such as --output=<file>.
    [Fact]
    public async Task Revisions_ComeAfterEndOfOptions()
    {
        var runner = Scripted(string.Empty);
        var client = Client(runner);

        await client.LogAsync("--output=x", 1, Token);
        await client.ShowFileAsync("--output=x", "f.txt", 1 << 24, Token);

        var withRevision = runner.Requests.Where(r => Subcommand(r) is "log" or "show").ToList();
        Assert.Equal(3, withRevision.Count);
        Assert.All(withRevision, request =>
        {
            var arguments = request.Arguments.ToList();
            var end = arguments.IndexOf("--end-of-options");
            Assert.True(end > 0, "--end-of-options is missing.");
            Assert.StartsWith("--output=x", arguments[end + 1], StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task NonZeroExitCode_IsGitFailedWithTheSubcommandAndTheFirstLineOfStderr()
    {
        var runner = new RecordingProcessRunner(request => Subcommand(request) == "config"
            ? Answer(string.Empty)
            : Result<ProcessOutput>.Success(new ProcessOutput(128, "", "fatal: bad revision 'nope'\nmore\n")));

        var result = await Client(runner).ShowFileAsync("nope", "f.txt", 1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.StartsWith("git show failed", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("fatal: bad revision 'nope'", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("more", result.Error.Message, StringComparison.Ordinal);
    }

    // An empty listing names no filter driver: git runs with no driver blanked.
    [Fact]
    public async Task NoFilterDrivers_EmptyConfigListing_IsNotAFailure()
    {
        var runner = new RecordingProcessRunner(request => Subcommand(request) == "config"
            ? Result<ProcessOutput>.Success(new ProcessOutput(0, "", "") { StandardOutputBytes = [] })
            : Answer(string.Empty));

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(2, runner.Requests.Count);
    }

    // git config --list has no "no match" exit code: exit 1 is a failed call like any other (fail closed, SPEC.md §7.13).
    [Fact]
    public async Task ConfigListingExitCodeOne_StopsTheOperation()
    {
        var runner = new RecordingProcessRunner(request => Subcommand(request) == "config"
            ? Result<ProcessOutput>.Success(new ProcessOutput(1, "", "error: something"))
            : Answer(string.Empty));

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Single(runner.Requests);
    }

    // Any other config failure stops the operation before git runs anything else (fail closed).
    [Fact]
    public async Task ConfigFailure_StopsTheOperation()
    {
        var runner = new RecordingProcessRunner(Result<ProcessOutput>.Success(new ProcessOutput(3, "", "error: bad config")));

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Single(runner.Requests);
    }

    [Fact]
    public async Task RunnerFailure_IsPassedOnUnchanged()
    {
        var timeout = new Error(ErrorCode.Timeout, "'git' did not finish within 2000 ms.");
        var runner = new RecordingProcessRunner(Result<ProcessOutput>.Failure(timeout));

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Same(timeout, result.Error);
    }

    [Fact]
    public void Constructor_RejectsMissingArguments()
    {
        var runner = Scripted(string.Empty);
        Assert.Throws<ArgumentNullException>(() => new GitClient(null!, GitLocators.Fixed(), Root));
        Assert.Throws<ArgumentNullException>(() => new GitClient(runner, null!, Root));
        Assert.Throws<ArgumentException>(() => new GitClient(runner, GitLocators.Fixed(), " "));
    }

    [Fact]
    public async Task BadArguments_AreBugsNotResults()
    {
        var client = Client(Scripted(string.Empty));

        await Assert.ThrowsAsync<ArgumentException>(() => client.LogAsync("", 1, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.LogAsync("HEAD", 0, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ShowFileAsync("HEAD", "", 1 << 24, Token));
    }

    // T1.13 (owner decision 2026-11-26): HEAD is checked with --verify --quiet; the revision comes after --end-of-options.
    [Fact]
    public async Task HasHeadCommit_IsRevParseVerifyQuiet_WithTheRevisionAfterEndOfOptions()
    {
        var runner = Scripted(TwoFilters);

        await Client(runner).HasHeadCommitAsync(Token);

        var revParse = Assert.Single(runner.Requests, request => Subcommand(request) == "rev-parse");
        Assert.Equal(["--verify", "--quiet", "--end-of-options", "HEAD^{commit}"], After(revParse, "rev-parse"));
    }

    // DECISIONS W4-d T4.5 (1): the revision tenet check asks about comes after --end-of-options, so it is never an option.
    [Fact]
    public async Task CommitExists_IsRevParseVerifyQuiet_WithTheRevisionAfterEndOfOptions()
    {
        var runner = Scripted(TwoFilters);

        await Client(runner).CommitExistsAsync("HEAD^1", Token);

        var revParse = Assert.Single(runner.Requests, request => Subcommand(request) == "rev-parse");
        Assert.Equal(["--verify", "--quiet", "--end-of-options", "HEAD^1^{commit}"], After(revParse, "rev-parse"));
    }

    // DECISIONS P3-9 (c): approved_by is read with one hardened `git config --get user.name`, after the filter listing.
    [Fact]
    public async Task FR09_UserName_IsOneGitConfigGetUserName_AfterTheFilterListing()
    {
        var runner = new RecordingProcessRunner(request => After(request, "config") is ["-z", "--list"] ? Answer(TwoFilters) : Answer("Ann Example\n"));

        var name = await Client(runner).UserNameAsync(Token);

        Assert.Equal("Ann Example", name.Value);
        Assert.Equal(2, runner.Requests.Count);
        Assert.Equal(["--get", "user.name"], After(runner.Requests[1], "config"));
        Assert.Contains("filter.evil.clean=", runner.Requests[1].Arguments);
    }

    // git config --get exits 1 when the key is not set: that is no name, not a failure; any other code is a failure.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(128, false)]
    public async Task FR09_UserName_ExitOneIsUnset_AnyOtherNonZeroExitIsGitFailed(int exitCode, bool unset)
    {
        var runner = new RecordingProcessRunner(request => After(request, "config") is ["-z", "--list"]
            ? Answer(TwoFilters)
            : Result<ProcessOutput>.Success(new ProcessOutput(exitCode, "", "error: something")));

        var name = await Client(runner).UserNameAsync(Token);

        if (unset)
        {
            Assert.True(name.IsSuccess);
            Assert.Null(name.Value);
        }
        else
        {
            Assert.Equal(ErrorCode.GitFailed, name.Error.Code);
        }
    }

    // Only the one line break git ends its answer with is removed; the caller checks what is left (SPEC.md §5.3).
    [Theory]
    [InlineData("Ann\n", "Ann")]
    [InlineData("Ann\r\n", "Ann")]
    [InlineData("Ann", "Ann")]
    [InlineData(" Ann B. \n", " Ann B. ")]
    [InlineData("Ann\nBob\n", "Ann\nBob")]
    public async Task FR09_UserName_RemovesOnlyTheFinalLineBreak(string output, string expected)
    {
        var runner = new RecordingProcessRunner(request => After(request, "config") is ["-z", "--list"] ? Answer(TwoFilters) : Answer(output));

        var name = await Client(runner).UserNameAsync(Token);

        Assert.Equal(expected, name.Value);
    }

    // The path is matched literally in any case (no glob, no magic pathspec), only against the index; -z output.
    [Fact]
    public async Task IndexEntries_AreOneLsFilesOfTheIndex_WithALiteralCaseInsensitivePathspecPerPathAfterTheDoubleDash()
    {
        var runner = Scripted(TwoFilters);

        await Index(runner).EntriesAsync([".tenet", ".tenet/tenet.db"], Token);

        var lsFiles = Assert.Single(runner.Requests, request => Subcommand(request) == "ls-files");
        Assert.Equal(["-z", "--stage", "--", ":(literal,icase).tenet", ":(literal,icase).tenet/tenet.db"], After(lsFiles, "ls-files"));
    }

    // SPEC.md §6 IGitIndex: no paths, no question, so no git process at all (not even the config query).
    [Fact]
    public async Task IndexEntries_ForNoPaths_RunNoGit()
    {
        var runner = Scripted(TwoFilters);

        var entries = await Index(runner).EntriesAsync([], Token);

        Assert.True(entries.IsSuccess);
        Assert.Empty(entries.Value);
        Assert.Empty(runner.Requests);
    }

    // A record that is not "<mode> <object> <stage>\t<path>\0" is refused, never guessed at: the guard must not read
    // half an answer as "not tracked" (SPEC.md §5.7, fail closed).
    [Theory]
    [InlineData("garbage\0")]
    [InlineData("100644 " + Sha1EmptyTree + " 0 .tenet/tenet.db\0")]
    [InlineData("100644 " + Sha1EmptyTree + " 0\t\0")]
    [InlineData("\t.tenet/tenet.db\0")]
    [InlineData("10064 " + Sha1EmptyTree + " 0\t.tenet/tenet.db\0")]
    [InlineData("100644 " + Sha1EmptyTree + "\t.tenet/tenet.db\0")]
    [InlineData("100644 nothex 0\t.tenet/tenet.db\0")]
    [InlineData("100644 " + Sha1EmptyTree + " 4\t.tenet/tenet.db\0")]
    [InlineData("100644 " + Sha1EmptyTree + " 0\n\t.tenet/tenet.db\0")]
    [InlineData("100644 " + Sha1EmptyTree + " 0\t.tenet/tenet.db")]
    [InlineData("100644 " + Sha1EmptyTree + " 0\t.tenet/config.yml\0" + "100644 " + Sha1EmptyTree + " 0\t.tenet/tenet.db")]
    public async Task IndexEntries_AMalformedRecord_FailsClosed(string listed)
    {
        var runner = new RecordingProcessRunner(request => Answer(Subcommand(request) == "config" ? TwoFilters : listed));

        var entries = await Index(runner).EntriesAsync([".tenet"], Token);

        Assert.Equal(ErrorCode.GitFailed, entries.Error.Code);
    }

    // With -z git writes a path as it is: a tab or a line break inside a path is part of it, and only NUL ends a record.
    [Fact]
    public async Task IndexEntries_ReadPathsWithTabsAndLineBreaks_Whole()
    {
        var listed =
            "100644 " + Sha1EmptyTree + " 0\t.tenet/a\tb\0" +
            "100644 " + Sha256EmptyTree + " 0\t.tenet/c\nd\r\0" +
            "160000 " + Sha1EmptyTree + " 0\tTENET~1\0";
        var runner = new RecordingProcessRunner(request => Answer(Subcommand(request) == "config" ? TwoFilters : listed));

        var entries = await Index(runner).EntriesAsync([".tenet"], Token);

        Assert.True(entries.IsSuccess, entries.IsSuccess ? null : entries.Error.Message);
        Assert.Equal(
            [new GitIndexEntry(".tenet/a\tb", false), new GitIndexEntry(".tenet/c\nd\r", false), new GitIndexEntry("TENET~1", true)],
            entries.Value);
    }

    // DECISIONS G4-b: git is started only by the full path found in PATH; when there is none, nothing runs, and the call
    // fails as the start of a missing git does, so hooks fail open and CI fails closed as before (SPEC.md §4).
    [Fact]
    public async Task FR19_GitNotFoundInPath_StartsNothing_AndIsAProcessStartFailure()
    {
        var runner = Scripted(TwoFilters);
        var client = new GitClient(runner, new NoPath(), Root);

        var results = new[]
        {
            (await client.VersionAsync(Token)).Error,
            (await client.DiffAsync(1 << 24, Token)).Error,
            (await client.HooksLocationAsync(Token)).Error,
            (await new GitIndex(runner, new NoPath(), Root).EntriesAsync([".tenet"], Token)).Error,
        };

        Assert.Empty(runner.Requests);
        Assert.All(results, error => Assert.Equal(ErrorCode.ProcessStartFailed, error.Code));
    }

    private static GitClient Client(RecordingProcessRunner runner) => new(runner, GitLocators.Fixed(), Root);

    private static GitIndex Index(RecordingProcessRunner runner) => new(runner, GitLocators.Fixed(), Root);

    // The config call gets the given config answer; every other call gets a one-commit log answer.
    private static RecordingProcessRunner Scripted(string configOutput) =>
        new(request => Answer(Subcommand(request) == "config" ? configOutput : OneCommitLog));

    private static Result<ProcessOutput> Answer(string standardOutput) =>
        Result<ProcessOutput>.Success(new ProcessOutput(0, standardOutput, "") { StandardOutputBytes = Encoding.UTF8.GetBytes(standardOutput) });

    private static string Subcommand(ProcessRequest request) => request.Arguments.First(Subcommands.Contains);

    private static List<string> BeforeSubcommand(ProcessRequest request) =>
        request.Arguments.TakeWhile(a => a != Subcommand(request)).ToList();

    private static List<string> After(ProcessRequest request, string subcommand) =>
        request.Arguments.SkipWhile(a => a != subcommand).Skip(1).ToList();

    private static Task RunAsync(RecordingProcessRunner runner, string operation) => operation switch
    {
        "log" => Client(runner).LogAsync("HEAD", 10, Token),
        "show" => Client(runner).ShowFileAsync("HEAD", "f.txt", 1 << 24, Token),
        "diff" => Client(runner).DiffAsync(1 << 24, Token),
        "staged diff" => Client(runner).StagedDiffAsync(1 << 24, Token),
        "hooks location" => Client(runner).HooksLocationAsync(Token),
        "has head" => Client(runner).HasHeadCommitAsync(Token),
        "user name" => Client(runner).UserNameAsync(Token),
        "index entries" => Index(runner).EntriesAsync([".tenet/tenet.db"], Token),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    private sealed class NoPath : IExecutableLocator
    {
        public Result<string> Locate(string name) =>
            Result<string>.Failure(new Error(ErrorCode.ProcessStartFailed, $"'{name}' was not found in any folder listed in PATH."));
    }
}

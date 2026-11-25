using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// What GitClient asks the process runner to run, checked without git (SPEC.md §7.13, R-SEC-10).
public sealed class GitClientCommandLineTests
{
    private const string Root = "/repo/root";
    private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const int SafeConfigLength = 6;

    public static TheoryData<string> Operations => ["log", "show", "diff", "staged diff"];

    // A log answer with one commit, so that LogAsync also runs its patch-id commands.
    private const string OneCommitLog =
        "\0" + "0123456789abcdef0123456789abcdef01234567\0" + "2026-11-25T10:00:00+00:00\0" + "Ann\0" + "msg\n\0" + "\nf.txt\0";

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_EveryCall_RunsGitInTheRepositoryWithTheSafeConfigFirst(string operation)
    {
        var runner = Answering(OneCommitLog);

        await RunAsync(new GitClient(runner, Root), operation);

        Assert.NotEmpty(runner.Requests);
        Assert.All(runner.Requests, request =>
        {
            Assert.Equal("git", request.FileName);
            Assert.Equal(
                ["-C", Root, "-c", "core.fsmonitor=false", "-c", "core.pager=cat"],
                request.Arguments.Take(6));
        });
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_EveryDiffProducingCall_TurnsOffExternalDiffAndTextconv(string operation)
    {
        var runner = Answering(OneCommitLog);

        await RunAsync(new GitClient(runner, Root), operation);

        var diffProducing = runner.Requests.Where(r => Subcommand(r) is "log" or "show" or "diff").ToList();
        Assert.NotEmpty(diffProducing);
        Assert.All(diffProducing, request =>
        {
            Assert.Contains("--no-ext-diff", request.Arguments);
            Assert.Contains("--no-textconv", request.Arguments);
        });
    }

    // --attr-source is a global option: it must come before the subcommand. The empty tree has no .gitattributes, so
    // no clean filter (or other driver) chosen by the repository's attributes can run.
    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_EveryDiffProducingCall_ReadsAttributesFromTheEmptyTree(string operation)
    {
        var runner = Answering(OneCommitLog);

        await RunAsync(new GitClient(runner, Root), operation);

        var diffProducing = runner.Requests.Where(r => Subcommand(r) is "log" or "show" or "diff").ToList();
        Assert.NotEmpty(diffProducing);
        Assert.All(diffProducing, request =>
        {
            var arguments = request.Arguments.ToList();
            var attributes = arguments.IndexOf("--attr-source=" + EmptyTree);
            Assert.True(attributes > 0, "--attr-source is missing.");
            Assert.True(attributes < arguments.IndexOf(Subcommand(request)), "--attr-source must precede the subcommand.");
        });
    }

    [Theory]
    [InlineData("log")]
    [InlineData("show")]
    public async Task FR19_LogAndShow_NeverVerifySignatures(string operation)
    {
        var runner = Answering(OneCommitLog);

        await RunAsync(new GitClient(runner, Root), operation);

        var calls = runner.Requests.Where(r => Subcommand(r) == operation).ToList();
        Assert.NotEmpty(calls);
        Assert.All(calls, request => Assert.Contains("--no-show-signature", request.Arguments));
    }

    [Fact]
    public async Task Log_ComputesPatchIdsWithGitPatchIdStableFromTheLogPatch()
    {
        var runner = Answering(OneCommitLog);

        await new GitClient(runner, Root).LogAsync("HEAD", 5, TestContext.Current.CancellationToken);

        var patchId = Assert.Single(runner.Requests, r => Subcommand(r) == "patch-id");
        Assert.Equal(["patch-id", "--stable"], patchId.Arguments.Skip(SafeConfigLength));
        Assert.Equal(OneCommitLog, patchId.StandardInput);
    }

    // A revision is data: after --end-of-options git never reads it as an option such as --output=<file>.
    [Fact]
    public async Task Revisions_ComeAfterEndOfOptions()
    {
        var runner = Answering(OneCommitLog);
        var client = new GitClient(runner, Root);

        await client.LogAsync("--output=x", 1, TestContext.Current.CancellationToken);
        await client.ShowFileAsync("--output=x", "f.txt", TestContext.Current.CancellationToken);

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
    public async Task NonZeroExitCode_IsGitFailedWithTheFirstLineOfStderr()
    {
        var runner = new RecordingProcessRunner(
            Result<ProcessOutput>.Success(new ProcessOutput(128, "", "fatal: bad revision 'nope'\nmore\n")));

        var result = await new GitClient(runner, Root).ShowFileAsync("nope", "f.txt", TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Contains("fatal: bad revision 'nope'", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("more", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunnerFailure_IsPassedOnUnchanged()
    {
        var timeout = new Error(ErrorCode.Timeout, "'git' did not finish within 2000 ms.");
        var runner = new RecordingProcessRunner(Result<ProcessOutput>.Failure(timeout));

        var result = await new GitClient(runner, Root).DiffAsync(TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Same(timeout, result.Error);
    }

    [Fact]
    public void Constructor_RejectsAMissingRunnerOrRoot()
    {
        var runner = Answering("");
        Assert.Throws<ArgumentNullException>(() => new GitClient(null!, Root));
        Assert.Throws<ArgumentException>(() => new GitClient(runner, " "));
    }

    [Fact]
    public async Task BadArguments_AreBugsNotResults()
    {
        var client = new GitClient(Answering(""), Root);
        var token = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentException>(() => client.LogAsync("", 1, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.LogAsync("HEAD", 0, token));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ShowFileAsync("HEAD", "", token));
    }

    // The first argument after the safe config that is not another global option.
    private static string Subcommand(ProcessRequest request) =>
        request.Arguments.Skip(SafeConfigLength).First(a => !a.StartsWith("--attr-source=", StringComparison.Ordinal));

    private static RecordingProcessRunner Answering(string standardOutput) =>
        new(Result<ProcessOutput>.Success(new ProcessOutput(0, standardOutput, "")));

    private static Task RunAsync(IGitClient client, string operation)
    {
        var token = TestContext.Current.CancellationToken;
        return operation switch
        {
            "log" => client.LogAsync("HEAD", 10, token),
            "show" => client.ShowFileAsync("HEAD", "f.txt", token),
            "diff" => client.DiffAsync(token),
            "staged diff" => client.StagedDiffAsync(token),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }
}

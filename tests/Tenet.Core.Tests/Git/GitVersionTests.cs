using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// SPEC.md §7.14: doctor checks that git is found and is 2.45 or later (§7.13), through the hardened GitClient only.
public sealed class GitVersionTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-version-root");
    private static readonly string EmptyAttributes = Path.Combine(Path.GetTempPath(), "tenet-empty-attributes");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void FR20_MinimumVersion_Is_2_45()
    {
        Assert.Equal(new Version(2, 45), GitVersion.Minimum);
    }

    // The same safe global options as every other call (§7.13), then --version: one call, no config listing first.
    [Fact]
    public async Task FR19_Version_RunsGitWithTheSafeGlobalOptions()
    {
        var runner = Answering(0, "git version 2.47.1\n", "");

        await Client(runner).VersionAsync(Token);

        var request = Assert.Single(runner.Requests);
        Assert.Equal("git", request.FileName);
        Assert.Equal(
            ["-C", Root, "--no-lazy-fetch", "--work-tree=" + Root, "-c", "core.fsmonitor=false",
             "-c", "core.pager=cat", "-c", "core.attributesFile=" + EmptyAttributes, "--version"],
            request.Arguments);
    }

    [Theory]
    [InlineData("git version 2.47.1\n", 2, 47, 1)]
    [InlineData("git version 2.45.0.windows.1\r\n", 2, 45, 0)]
    [InlineData("git version 2.50.1 (Apple Git-155)\n", 2, 50, 1)]
    [InlineData("git version 3.0\n", 3, 0, 0)]
    public async Task FR20_Version_IsReadFromGitsAnswer(string answer, int major, int minor, int patch)
    {
        var result = await Client(Answering(0, answer, "")).VersionAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(new Version(major, minor, patch), result.Value);
    }

    // git before 2.45 does not know --no-lazy-fetch and stops with its usage exit code 129; that alone shows it is too old.
    [Fact]
    public async Task FR20_GitThatDoesNotKnowNoLazyFetch_IsReportedAsOlderThan_2_45()
    {
        var result = await Client(Answering(129, "", "unknown option: --no-lazy-fetch\nusage: git [-v | --version] ...\n")).VersionAsync(Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitTooOld, result.Error.Code);
        Assert.Contains("older than 2.45", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not git\n")]
    [InlineData("git version x.y\n")]
    public async Task FR20_AnAnswerThatIsNotAVersion_IsAGitFailure(string answer)
    {
        var result = await Client(Answering(0, answer, "")).VersionAsync(Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
    }

    [Fact]
    public async Task FR20_GitNotFound_IsPassedOn()
    {
        var runner = new RecordingProcessRunner(
            Result<ProcessOutput>.Failure(new Error(ErrorCode.ProcessStartFailed, "git could not be started.")));

        var result = await Client(runner).VersionAsync(Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ProcessStartFailed, result.Error.Code);
    }

    // The machine that runs the tests has a git Tenet supports.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FR20_RealGit_ReportsItsVersion()
    {
        using var repository = await TempGitRepository.CreateAsync();

        var result = await repository.Client().VersionAsync(Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.True(result.Value >= GitVersion.Minimum, result.Value.ToString());
    }

    private static GitClient Client(RecordingProcessRunner runner) => new(runner, Root, EmptyAttributes);

    private static RecordingProcessRunner Answering(int exitCode, string standardOutput, string standardError) =>
        new(Result<ProcessOutput>.Success(new ProcessOutput(exitCode, standardOutput, standardError)));
}

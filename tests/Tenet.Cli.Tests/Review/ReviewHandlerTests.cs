using Tenet.Cli.Review;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Review;

// SPEC.md §7.7 exit codes (DECISIONS P3-9 (h), (r)): a database or git failure is 1, a config error 2; the message is
// escaped (R-SEC-9).
public sealed class ReviewHandlerTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("tenet-tests-review-").FullName;

    public ReviewHandlerTests()
    {
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        Directory.CreateDirectory(Path.Combine(root, ".tenet"));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData(ErrorCode.DatabaseBusy, 1)]
    [InlineData(ErrorCode.GitFailed, 1)]
    [InlineData(ErrorCode.ConfigInvalid, 2)]
    [InlineData(ErrorCode.DatabaseNewerThanTenet, 2)]
    public async Task FR09_AFailureToOpen_ExitsWithItsCode(ErrorCode code, int expected)
    {
        var (exitCode, stderr) = await RunAsync(new Error(code, "it failed."));

        Assert.Equal((expected, "tenet: review stopped: it failed.\n"), (exitCode, stderr));
    }

    [Fact]
    public async Task FR09_AFailureMessage_IsEscaped()
    {
        var (_, stderr) = await RunAsync(new Error(ErrorCode.DatabaseBusy, "bad \u001b[2J\nnext"));

        Assert.Equal("tenet: review stopped: bad \\x1B[2J\\x0Anext\n", stderr);
    }

    private async Task<(int ExitCode, string Stderr)> RunAsync(Error failure)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var handler = new ReviewHandler(
            TextReader.Null, stdout, stderr, () => root, (_, _) => Task.FromResult(Result<ReviewGraph>.Failure(failure)));
        var exitCode = await handler.RunAsync(TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, stdout.ToString());
        return (exitCode, stderr.ToString());
    }
}

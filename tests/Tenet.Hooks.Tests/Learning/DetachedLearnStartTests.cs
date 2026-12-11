using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Core.Hooks;
using Tenet.Core.Processes;
using Tenet.Core.Results;
using Tenet.Hooks.Learning;

namespace Tenet.Hooks.Tests.Learning;

// SPEC.md §3.1, DECISIONS P2-32 (e), (h): the detached learn start after a hook's work never changes the hook's outcome.
// A hook whose time is already up starts nothing, and a starter that throws is logged and the hook's own result kept.
public sealed class DetachedLearnStartTests
{
    private static readonly HookRequest Request = new GitHookRequest(HookEvent.PostCommit, "/work");

    private static HookWork Succeeds => (_, _) => Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));

    [Fact]
    public async Task WhenTheHookIsAlreadyCancelled_NothingIsStarted_AndTheResultIsKept()
    {
        var starter = new Starter();
        var work = new DetachedLearnStart(starter, "/repo", auto: true, NullLogger<DetachedLearnStart>.Instance).After(Succeeds);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await work(Request, cancelled.Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, starter.Calls);
    }

    [Fact]
    public async Task WhenTheStarterThrows_TheHookStillSucceeds()
    {
        var starter = new Starter { Throw = new InvalidOperationException("planted") };
        var work = new DetachedLearnStart(starter, "/repo", auto: true, NullLogger<DetachedLearnStart>.Instance).After(Succeeds);

        var result = await work(Request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Same(HookResponse.Nothing, result.Value);
        Assert.Equal(1, starter.Calls);
    }

    private sealed class Starter : IDetachedTenetStarter
    {
        public int Calls { get; private set; }

        public Exception? Throw { get; init; }

        public Result StartDetached(IReadOnlyList<string> arguments, string workingDirectory)
        {
            Calls++;
            return Throw is { } exception ? throw exception : Result.Success();
        }
    }
}

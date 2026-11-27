using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Tests;

// SPEC.md §3.1: each event has its own work, registered by the composition root; an event with none does nothing.
public sealed class HookEventRouterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunsTheWorkRegisteredForTheRequestsEvent()
    {
        var ran = new List<string>();
        var router = new HookEventRouter(new Dictionary<HookEvent, HookWork>
        {
            [HookEvent.PostCommit] = (_, _) => Record(ran, "post-commit"),
            [HookEvent.PreCommit] = (_, _) => Record(ran, "pre-commit"),
        });

        var result = await router.RunAsync(new GitHookRequest(HookEvent.PostCommit, "/work"), Token);

        Assert.Same(HookResponse.Nothing, result.Value);
        Assert.Equal(["post-commit"], ran);
    }

    [Fact]
    public async Task AnEventWithNoWork_DoesNothing()
    {
        var router = new HookEventRouter(new Dictionary<HookEvent, HookWork>());

        var result = await router.RunAsync(new GitHookRequest(HookEvent.PreCommit, "/work"), Token);

        Assert.Same(HookResponse.Nothing, result.Value);
    }

    private static Task<Result<HookResponse>> Record(List<string> ran, string name)
    {
        ran.Add(name);
        return Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));
    }
}

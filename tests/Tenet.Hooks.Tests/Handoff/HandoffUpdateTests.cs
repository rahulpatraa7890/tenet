using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Hooks;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Hooks.Handoff;

namespace Tenet.Hooks.Tests.Handoff;

// FR-14, SPEC.md §3.1, §3.3, §7.10 (DECISIONS W4-f T5.4-1, T5.4-4, T4.6-2): after an agent hook's capture, the handoff of
// the hook's own session is built and saved, then HANDOFF.md is written from all rows. A failure is only logged and
// never changes the hook's own result.
public sealed class HandoffUpdateTests
{
    private const string Session = "8506cba0-dc2b-4887-9581-6f49ac931a35";
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly HookRequest Agent =
        new AgentHookRequest(HookEvent.PostToolUse, "/repo", AiTool.ClaudeCode, Session, null, null);

    private readonly List<string> calls = [];
    private readonly FakeBuilder builder;
    private readonly FakeStore store;
    private readonly FakeWriter writer;

    public HandoffUpdateTests()
    {
        builder = new FakeBuilder(calls);
        store = new FakeStore(calls);
        writer = new FakeWriter(calls);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HandoffUpdate Update() => new(builder, store, writer, new FixedClock(Now), NullLogger<HandoffUpdate>.Instance);

    [Fact]
    public async Task FR14_AnAgentHook_SavesItsOwnSession_ThenWritesTheFile()
    {
        var result = await Update().RunAsync(Agent, Token);

        Assert.True(result.IsSuccess);
        Assert.Equal(["build " + Session, "save " + Session, "write"], calls);
        Assert.Equal(Now, store.UpdatedAt);
    }

    [Fact]
    public async Task FR14_AGitHook_DoesNothing()
    {
        var result = await Update().RunAsync(new GitHookRequest(HookEvent.PostCommit, "/repo"), Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task FR14_ABuildFailure_IsReturned_AndNothingIsSavedOrWritten()
    {
        builder.Failure = new Error(ErrorCode.DatabaseBusy, "locked");

        var result = await Update().RunAsync(Agent, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, result.Error.Code);
        Assert.Equal(["build " + Session], calls);
    }

    [Fact]
    public async Task FR14_ASaveFailure_IsReturned_AndNothingIsWritten()
    {
        store.Failure = new Error(ErrorCode.DatabaseBusy, "locked");

        var result = await Update().RunAsync(Agent, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, result.Error.Code);
        Assert.Equal(["build " + Session, "save " + Session], calls);
    }

    [Fact]
    public async Task FR14_AWriteFailure_IsReturned()
    {
        writer.Failure = new Error(ErrorCode.PathIsLink, "a link");

        Assert.Equal(ErrorCode.PathIsLink, (await Update().RunAsync(Agent, Token)).Error.Code);
    }

    // The stop hook (T5.4-1): the handoff comes after the hook's own work, whose result is kept.
    [Fact]
    public async Task FR14_After_RunsTheHandoffAfterTheWork_AndKeepsTheWorksResult()
    {
        var response = HookResponse.Violations("tenet: a violation", hasBlockModeViolation: true);
        HookWork work = (_, _) =>
        {
            calls.Add("capture");
            return Task.FromResult(Result<HookResponse>.Success(response));
        };

        var result = await Update().After(work)(Agent, Token);

        Assert.Same(response, result.Value);
        Assert.Equal(["capture", "build " + Session, "save " + Session, "write"], calls);
    }

    // T4.6-2: a handoff failure is only logged; a failed capture still keeps its own failure, and the handoff still runs.
    [Fact]
    public async Task FR14_After_AHandoffFailure_NeverChangesTheResult()
    {
        writer.Failure = new Error(ErrorCode.FileWriteFailed, "disk full");
        var captureFailure = new Error(ErrorCode.DatabaseBusy, "capture locked");
        HookWork succeeds = (_, _) => Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));
        HookWork fails = (_, _) => Task.FromResult(Result<HookResponse>.Failure(captureFailure));

        var succeeded = await Update().After(succeeds)(Agent, Token);
        var failed = await Update().After(fails)(Agent, Token);

        Assert.Same(HookResponse.Nothing, succeeded.Value);
        Assert.Same(captureFailure, failed.Error);
        Assert.Equal(2, calls.Count(call => call == "write"));
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class FakeBuilder(List<string> calls) : IHandoffStateBuilder
    {
        public Error? Failure { get; set; }

        public Task<Result<HandoffState>> BuildAsync(string sessionId, CancellationToken cancellationToken)
        {
            calls.Add("build " + sessionId);
            return Task.FromResult(Failure is { } failure
                ? Result<HandoffState>.Failure(failure)
                : Result<HandoffState>.Success(new HandoffState(sessionId, null, [], null, [], [])));
        }
    }

    private sealed class FakeStore(List<string> calls) : IHandoffStore
    {
        public Error? Failure { get; set; }

        public DateTimeOffset? UpdatedAt { get; private set; }

        public Task<Result> SaveAsync(HandoffState state, DateTimeOffset updatedAt, CancellationToken cancellationToken)
        {
            calls.Add("save " + state.SessionId);
            UpdatedAt = updatedAt;
            return Task.FromResult(Failure is { } failure ? Result.Failure(failure) : Result.Success());
        }

        public Task<Result<IReadOnlyList<Tenet.Core.Domain.Handoff>>> ListUpdatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the writer reads the rows");
    }

    private sealed class FakeWriter(List<string> calls) : IHandoffWriter
    {
        public Error? Failure { get; set; }

        public Task<Result<string>> RenderAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("hooks write the file");

        public Task<Result> WriteAsync(CancellationToken cancellationToken)
        {
            calls.Add("write");
            return Task.FromResult(Failure is { } failure ? Result.Failure(failure) : Result.Success());
        }
    }
}

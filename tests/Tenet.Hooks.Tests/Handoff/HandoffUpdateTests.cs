using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Hooks;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Hooks.Handoff;
using Tenet.Hooks.Tests.Checks;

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
    private readonly RecordingLogger<HandoffUpdate> logger = new();

    public HandoffUpdateTests()
    {
        builder = new FakeBuilder(calls);
        store = new FakeStore(calls);
        writer = new FakeWriter(calls);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HandoffUpdate Update() => new(builder, store, writer, new FixedClock(Now), logger);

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
        var response = HookResponse.Violations("tenet: a violation", hasBlockModeViolation: false);
        HookWork work = (_, _) =>
        {
            calls.Add("capture");
            return Task.FromResult(Result<HookResponse>.Success(response));
        };

        var result = await Update().After(work, Plenty)(Agent, Token);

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

        var succeeded = await Update().After(succeeds, Plenty)(Agent, Token);
        var failed = await Update().After(fails, Plenty)(Agent, Token);

        Assert.Same(HookResponse.Nothing, succeeded.Value);
        Assert.Same(captureFailure, failed.Error);
        Assert.Equal(2, calls.Count(call => call == "write"));
    }

    // SPEC.md §3.3: the handoff starts only when at least 300 ms of work time remain before Tenet's stop point; a skip is
    // only logged and the work's result is kept.
    [Theory]
    [InlineData(0)]
    [InlineData(299)]
    public async Task FR14_After_LessThan300MsLeft_SkipsTheHandoff_AndKeepsTheWorksResult(int leftMs)
    {
        HookWork work = (_, _) =>
        {
            calls.Add("capture");
            return Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));
        };

        var result = await Update().After(work, () => TimeSpan.FromMilliseconds(leftMs))(Agent, Token);

        Assert.Same(HookResponse.Nothing, result.Value);
        Assert.Equal(["capture"], calls);
    }

    [Fact]
    public async Task FR14_After_Exactly300MsLeft_RunsTheHandoff()
    {
        HookWork work = (_, _) => Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));

        await Update().After(work, () => TimeSpan.FromMilliseconds(300))(Agent, Token);

        Assert.Equal(["build " + Session, "save " + Session, "write"], calls);
    }

    // The time left is read after the work, not before it: a slow capture leaves no time for the handoff.
    [Fact]
    public async Task FR14_After_TheTimeLeft_IsReadAfterTheWork()
    {
        var left = TimeSpan.FromSeconds(1);
        HookWork work = (_, _) =>
        {
            left = TimeSpan.FromMilliseconds(100);
            return Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));
        };

        await Update().After(work, () => left)(Agent, Token);

        Assert.Empty(calls);
    }

    // Owner, 2026-12-18 (DECISIONS T5.4-a6): when the work's result is a block (exit 2), the handoff is skipped and only
    // logged, so a slow handoff (SQLite ignores cancellation) can never turn a block into a fail-open exit.
    [Fact]
    public async Task FR14_After_ABlockResult_SkipsTheHandoff_AndKeepsTheBlock()
    {
        var response = HookResponse.Violations("tenet: a violation", hasBlockModeViolation: true);
        HookWork work = (_, _) =>
        {
            calls.Add("capture");
            return Task.FromResult(Result<HookResponse>.Success(response));
        };

        var result = await Update().After(work, Plenty)(Agent, Token);

        Assert.Same(response, result.Value);
        Assert.Equal(["capture"], calls);
        Assert.Contains("the hook's result is a block", Assert.Single(logger.Entries).Message, StringComparison.Ordinal);
    }

    // A handoff stopped by a lowered checks.timeout_ms (an OperationCanceledException) is only logged: the capture's
    // result is kept, so a successful capture never turns into a fail-open exit.
    [Fact]
    public async Task FR14_After_ACancelledHandoff_KeepsTheWorksResult()
    {
        writer.Throws = new OperationCanceledException();
        var response = HookResponse.Violations("tenet: a violation", hasBlockModeViolation: false);
        HookWork work = (_, _) => Task.FromResult(Result<HookResponse>.Success(response));

        var result = await Update().After(work, Plenty)(Agent, Token);

        Assert.Same(response, result.Value);
    }

    // Stop: capture → handoff → learn. A cancelled handoff after a successful capture still lets learn start.
    [Fact]
    public async Task FR14_Stop_ACancelledHandoff_StillStartsLearn_WhenTheCaptureSucceeded()
    {
        writer.Throws = new OperationCanceledException();
        var starter = new CountingStarter();
        HookWork capture = (_, _) => Task.FromResult(Result<HookResponse>.Success(HookResponse.Nothing));
        var learn = new Tenet.Hooks.Learning.DetachedLearnStart(
            starter, "/repo", auto: true, NullLogger<Tenet.Hooks.Learning.DetachedLearnStart>.Instance);
        var stopRequest = new AgentHookRequest(HookEvent.Stop, "/repo", AiTool.ClaudeCode, Session, null, null);

        var result = await learn.After(Update().After(capture, Plenty))(stopRequest, Token);

        Assert.Same(HookResponse.Nothing, result.Value);
        Assert.Equal(1, starter.Starts);
    }

    private static TimeSpan Plenty() => TimeSpan.FromSeconds(10);

    private sealed class CountingStarter : IDetachedTenetStarter
    {
        public int Starts { get; private set; }

        public Result StartDetached(IReadOnlyList<string> arguments, string workingDirectory)
        {
            Starts++;
            return Result.Success();
        }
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

        public Task<Result<IReadOnlyList<SessionHandoff>>> ListUpdatedSinceAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the writer reads the rows");
    }

    private sealed class FakeWriter(List<string> calls) : IHandoffWriter
    {
        public Error? Failure { get; set; }

        public Task<Result<string>> RenderAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("hooks write the file");

        public Exception? Throws { get; set; }

        public Task<Result> WriteAsync(CancellationToken cancellationToken)
        {
            if (Throws is { } exception)
            {
                throw exception;
            }

            calls.Add("write");
            return Task.FromResult(Failure is { } failure ? Result.Failure(failure) : Result.Success());
        }
    }
}

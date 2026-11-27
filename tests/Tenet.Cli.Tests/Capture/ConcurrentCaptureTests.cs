using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Hooks.Capture;
using Tenet.Profiles.Models;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// Two hook calls of one session at once (Claude Code runs hooks in parallel): the second one to save finds the lines
/// already stored (§7.1 step 7). It read the session's model before the first one stored the transcript's model, so
/// it must not write that stale model back (SPEC.md §7.9; T1.13 security review N2). The race is made deterministic:
/// the other hook runs whole inside this hook's save.
/// </summary>
public sealed class ConcurrentCaptureTests : IDisposable
{
    private const string TranscriptModel = "claude-haiku-5-5";

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose() => repository.Dispose();

    [Theory]
    [InlineData(HookEvent.PostToolUse, null, TranscriptModel, "active")]
    [InlineData(HookEvent.Stop, null, TranscriptModel, "ended")]
    [InlineData(HookEvent.ModelSwitch, "claude-opus-9", "claude-opus-9", "active")]
    public async Task FR13_AHookWhoseLinesAnotherHookStoredFirst_KeepsThatHooksModel(
        HookEvent hookEvent, string? payloadModel, string expectedModel, string expectedStatus)
    {
        repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")); // creates the database and the session
        Assert.Equal("unknown", await repository.ScalarAsync("SELECT model FROM sessions;"));
        repository.WriteFixtureTranscript();
        var other = Capture(new SqliteCaptureBatchStore(repository.Connections));
        var racing = new RacingBatchStore(
            new SqliteCaptureBatchStore(repository.Connections),
            () => other.CaptureAsync(Request(HookEvent.PostToolUse, null), Token));

        var captured = await Capture(racing).CaptureAsync(Request(hookEvent, payloadModel), Token);

        Assert.True(captured.IsSuccess, captured.IsSuccess ? null : captured.Error.Message);
        Assert.True(racing.OtherRan);
        Assert.Equal(expectedModel, await repository.ScalarAsync("SELECT model FROM sessions;"));
        Assert.Equal(expectedStatus, await repository.ScalarAsync("SELECT status FROM sessions;"));
    }

    private AgentSessionCapture Capture(ICaptureBatchStore batches)
    {
        var sessions = new SqliteSessionStore(repository.Connections);
        var ingest = new TranscriptIngest(
            new ClaudeCodeTranscriptParser(), redactor, sessions, batches, NullLogger<TranscriptIngest>.Instance);
        return new AgentSessionCapture(
            repository.Root, sessions, ingest, new SessionModelResolver(ModelResolutionSteps.InSpecOrder()), redactor, new SystemClock());
    }

    private AgentHookRequest Request(HookEvent hookEvent, string? model) =>
        new(hookEvent, repository.Root, AiTool.ClaudeCode, CaptureRepository.SessionId, repository.TranscriptPath, model);

    /// <summary>Runs the other hook whole before its first save, so that save finds the lines already stored.</summary>
    private sealed class RacingBatchStore(ICaptureBatchStore inner, Func<Task<Result>> otherHook) : ICaptureBatchStore
    {
        public bool OtherRan { get; private set; }

        public async Task<Result<bool>> SaveAsync(CaptureBatch batch, CancellationToken cancellationToken)
        {
            if (!OtherRan)
            {
                OtherRan = true;
                var other = await otherHook();
                Assert.True(other.IsSuccess, other.IsSuccess ? null : other.Error.Message);
            }

            return await inner.SaveAsync(batch, cancellationToken);
        }
    }
}

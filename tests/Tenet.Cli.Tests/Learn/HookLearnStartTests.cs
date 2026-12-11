using Tenet.Cli.Tests.Capture;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Learn;

/// <summary>
/// SPEC.md §3.1 and DECISIONS P2-32 (e): the Stop and post-commit hooks start <c>tenet learn</c> detached, from the
/// repository root, only when <c>learning.auto</c> is on and the event's own work succeeded; a start that fails is only
/// logged and the hook's outcome is unchanged (fail open, R-ARCH-5). No other event starts it. The starter is a fake
/// that starts nothing.
/// </summary>
public sealed class HookLearnStartTests : IDisposable
{
    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly RecordingStarter starter = new();

    public void Dispose() => repository.Dispose();

    [Fact]
    public void Stop_WithLearningAuto_StartsLearn_FromTheRepositoryRoot()
    {
        repository.WriteFixtureTranscript();

        var result = repository.Hook("claude-code", "stop", repository.Payload("Stop", ",\"stop_hook_active\":false"), learnStarter: starter);

        Assert.Equal((0, "", ""), result);
        var call = Assert.Single(starter.Calls);
        Assert.Equal(["learn"], call.Arguments);
        Assert.Equal(repository.Root, call.WorkingDirectory);
    }

    [Fact]
    public void PostCommit_WithLearningAuto_StartsLearn()
    {
        var result = repository.Hook("git", "post-commit", [], learnStarter: starter);

        Assert.Equal((0, "", ""), result);
        Assert.Equal(["learn"], Assert.Single(starter.Calls).Arguments);
    }

    [Theory]
    [InlineData("claude-code", "stop")]
    [InlineData("git", "post-commit")]
    public void WithLearningAutoOff_NothingIsStarted(string tool, string hookEvent)
    {
        using var off = CaptureRepository.Create("version: 1\nlearning:\n  auto: false\n");

        var result = off.Hook(tool, hookEvent, off.Payload("Stop"), learnStarter: starter);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(starter.Calls);
    }

    [Theory]
    [InlineData("session-start", "SessionStart")]
    [InlineData("post-tool-use", "PostToolUse")]
    [InlineData("model-switch", "PostModelSwitch")]
    public void OtherEvents_NeverStartLearn(string hookEvent, string payloadEvent)
    {
        repository.WriteFixtureTranscript();

        repository.Hook("claude-code", hookEvent, repository.Payload(payloadEvent), learnStarter: starter);

        Assert.Empty(starter.Calls);
    }

    // The event's own work failed (the database stayed locked): the hook fails open and starts nothing.
    [Fact]
    public async Task Stop_WhenItsWorkFails_StartsNothing()
    {
        repository.Hook("claude-code", "session-start", repository.Payload("SessionStart"));
        await using var holder = await repository.Connections.OpenAsync(CaptureRepository.Token);
        await using var writeLock = holder.BeginTransaction(deferred: false);

        var (exitCode, _, stderr) = repository.Hook("claude-code", "stop", repository.Payload("Stop"), learnStarter: starter);

        Assert.Equal(1, exitCode);
        Assert.StartsWith("tenet: hook stopped: ", stderr, StringComparison.Ordinal);
        Assert.Empty(starter.Calls);
    }

    // A start that fails changes nothing for the AI tool or git: the hook still succeeds quietly, and the log says why.
    [Theory]
    [InlineData("claude-code", "stop")]
    [InlineData("git", "post-commit")]
    public void WhenTheStartFails_TheHookStillSucceeds_AndTheFailureIsLogged(string tool, string hookEvent)
    {
        starter.Outcome = Result.Failure(new Error(ErrorCode.ProcessStartFailed, "planted start failure"));

        var result = repository.Hook(tool, hookEvent, repository.Payload("Stop"), learnStarter: starter);

        Assert.Equal((0, "", ""), result);
        Assert.Single(starter.Calls);
        Assert.Contains("planted start failure", ReadLogs(), StringComparison.Ordinal);
    }

    // DECISIONS P2-32 (h): a starter that throws is logged, and the hook keeps its own success.
    [Theory]
    [InlineData("claude-code", "stop")]
    [InlineData("git", "post-commit")]
    public void WhenTheStarterThrows_TheHookStillSucceeds_AndItIsLogged(string tool, string hookEvent)
    {
        starter.Throws = new InvalidOperationException("planted start exception");

        var result = repository.Hook(tool, hookEvent, repository.Payload("Stop"), learnStarter: starter);

        Assert.Equal((0, "", ""), result);
        Assert.Single(starter.Calls);
        Assert.Contains("planted start exception", ReadLogs(), StringComparison.Ordinal);
    }

    private string ReadLogs()
    {
        var logs = Path.Combine(repository.Root, ".tenet", "logs");
        return string.Concat(Directory.EnumerateFiles(logs).Select(path =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }));
    }
}

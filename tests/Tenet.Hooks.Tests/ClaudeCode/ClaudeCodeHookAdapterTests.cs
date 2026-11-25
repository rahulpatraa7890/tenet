using System.Text;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Hooks.ClaudeCode;

namespace Tenet.Hooks.Tests.ClaudeCode;

/// <summary>
/// The Claude Code adapter against the real redacted payloads of spike T0.8 (<c>tests/fixtures/claude-code-hooks/</c>)
/// and hand-written ones (SPEC.md §3.2, §7.1 step 1).
/// </summary>
public sealed class ClaudeCodeHookAdapterTests
{
    private const string FixtureSessionId = "<UUID>";
    private const string FixtureCwd = @"C:\Users\<USER>\AppData\Local\Temp\claude\<HASH>\<UUID>\scratchpad\cc-capture\proj";
    private const string FixtureTranscript =
        @"C:\Users\<USER>\.claude\projects\C--Users-<USER>-AppData-Local-Temp-claude-<HASH>-<UUID>-scratchpad-cc-capture-proj\<UUID>.jsonl";

    // The process's own folder; the adapter must use the payload's cwd instead.
    private const string ProcessFolder = "/not/the/session/folder";

    /// <summary>Payloads that are not usable: not JSON, not an object, or without a required field of the right kind.</summary>
    public static TheoryData<string> UnusablePayloads =>
    [
        "",
        "   ",
        "not json",
        "{\"session_id\":\"s-1\",",
        "[]",
        "null",
        "42",
        "\"text\"",
        "{}",
        """{"transcript_path":"/work/t.jsonl","cwd":"/work/demo"}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl"}""",
        """{"session_id":"","transcript_path":"/work/t.jsonl","cwd":"/work/demo"}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":"  "}""",
        """{"session_id":7,"transcript_path":"/work/t.jsonl","cwd":"/work/demo"}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":null}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":{"path":"/work/demo"}}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":"/work/demo","x":""" + Nested(100) + "}",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("SessionStart.json", "session-start", HookEvent.SessionStart)]
    [InlineData("PostToolUse.json", "post-tool-use", HookEvent.PostToolUse)]
    [InlineData("Stop.json", "stop", HookEvent.Stop)]
    public async Task FR01_RealPayload_YieldsSessionTranscriptAndCwd(string fixture, string hookEvent, HookEvent expected)
    {
        using var payload = ClaudeCodePayloads.Fixture(fixture);

        var result = await ReadAsync(hookEvent, payload);

        Assert.Equal(
            new AgentHookRequest(expected, FixtureCwd, AiTool.ClaudeCode, FixtureSessionId, FixtureTranscript, Model: null),
            Assert.IsType<AgentHookRequest>(result.Value));
    }

    [Fact]
    public async Task SessionStart_WithAModel_YieldsTheModel()
    {
        using var payload = WithFields("\"source\":\"startup\",\"model\":\"claude-opus-5-5\"");

        var request = await ReadRequestAsync("session-start", payload);

        Assert.Equal("claude-opus-5-5", request.Model);
    }

    // T0.8: the live SessionStart payload had no model; it is only sometimes present.
    [Fact]
    public async Task SessionStart_WithoutAModel_HasNoModel()
    {
        using var payload = ClaudeCodePayloads.Fixture("SessionStart.json");

        var request = await ReadRequestAsync("session-start", payload);

        Assert.Null(request.Model);
    }

    // Written from the hooks reference: PostModelSwitch has from_model and to_model (live capture in T1.13).
    [Fact]
    public async Task ModelSwitch_YieldsTheModelSwitchedTo()
    {
        using var payload = WithFields("\"from_model\":\"claude-haiku-5-5\",\"to_model\":\"claude-opus-5-5\"");

        var request = await ReadRequestAsync("model-switch", payload);

        Assert.Equal(HookEvent.ModelSwitch, request.Event);
        Assert.Equal("claude-opus-5-5", request.Model);
    }

    // The model is read only where the hooks reference puts it; another event's model field is not trusted as one.
    [Theory]
    [InlineData("post-tool-use", "\"model\":\"claude-opus-5-5\"")]
    [InlineData("stop", "\"model\":\"claude-opus-5-5\",\"to_model\":\"claude-opus-5-5\"")]
    [InlineData("session-start", "\"to_model\":\"claude-opus-5-5\"")]
    [InlineData("model-switch", "\"model\":\"claude-opus-5-5\"")]
    public async Task ModelField_OfAnotherEvent_IsNotRead(string hookEvent, string fields)
    {
        using var payload = WithFields(fields);

        var request = await ReadRequestAsync(hookEvent, payload);

        Assert.Null(request.Model);
    }

    // Unknown fields are ignored (new ones appear between versions), and so is a model field of an unexpected kind.
    [Theory]
    [InlineData("\"model\":{\"id\":\"claude-opus-5-5\"}")]
    [InlineData("\"model\":42")]
    [InlineData("\"model\":null")]
    [InlineData("\"model\":\"\"")]
    [InlineData("\"model\":\"   \"")]
    public async Task SessionStart_ModelOfAnUnexpectedKind_IsIgnored(string fields)
    {
        using var payload = WithFields(fields);

        var request = await ReadRequestAsync("session-start", payload);

        Assert.Null(request.Model);
    }

    [Fact]
    public async Task FR03_UnknownFields_AreIgnored()
    {
        using var plain = ClaudeCodePayloads.Minimal();
        using var extended = WithFields("\"future_field\":{\"a\":[1,2,3]},\"another\":true,\"effort\":{\"level\":\"high\"}");

        Assert.Equal(await ReadRequestAsync("stop", plain), await ReadRequestAsync("stop", extended));
    }

    // SPEC.md §7.1 step 3: a missing transcript is normal; the rest of the hook (checks) still runs.
    [Theory]
    [InlineData("""{"session_id":"s-1","cwd":"/work/demo"}""")]
    [InlineData("""{"session_id":"s-1","transcript_path":null,"cwd":"/work/demo"}""")]
    [InlineData("""{"session_id":"s-1","transcript_path":"","cwd":"/work/demo"}""")]
    [InlineData("""{"session_id":"s-1","transcript_path":5,"cwd":"/work/demo"}""")]
    public async Task PayloadWithoutATranscriptPath_IsRead_WithNoTranscript(string json)
    {
        using var payload = ClaudeCodePayloads.FromText(json);

        var request = await ReadRequestAsync("post-tool-use", payload);

        Assert.Equal(new AgentHookRequest(HookEvent.PostToolUse, "/work/demo", AiTool.ClaudeCode, "s-1", null, null), request);
    }

    [Fact]
    public async Task Request_UsesThePayloadsCwd_NotTheProcessFolder()
    {
        using var payload = ClaudeCodePayloads.Minimal();

        var request = await ReadRequestAsync("stop", payload);

        Assert.Equal("/work/demo", request.WorkingDirectory);
    }

    [Theory]
    [MemberData(nameof(UnusablePayloads))]
    public async Task UnusablePayload_IsAnExpectedFailure(string json)
    {
        using var payload = ClaudeCodePayloads.FromText(json);

        var result = await ReadAsync("stop", payload);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
    }

    // A string that cannot be decoded (invalid UTF-8, or a lone surrogate escape) is an unusable payload, not a crash.
    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { 0xC3 })]
    public async Task SessionIdWithInvalidUtf8_IsAnExpectedFailure(byte[] badBytes)
    {
        byte[] json = [.. "{\"session_id\":\"a"u8, .. badBytes, .. "\",\"cwd\":\"/work/demo\"}"u8];
        using var payload = new MemoryStream(json);

        var result = await ReadAsync("stop", payload);

        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
    }

    [Fact]
    public async Task SessionIdWithALoneSurrogate_IsAnExpectedFailure()
    {
        using var payload = ClaudeCodePayloads.FromText("""{"session_id":"a\ud800b","cwd":"/work/demo"}""");

        var result = await ReadAsync("stop", payload);

        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
    }

    // R-ERR-5: the error message is shown on stderr, so it never repeats payload text, which may hold a secret.
    [Theory]
    [InlineData("""{"session_id":"SECRET-MARKER","transcript_path":"/work/t.jsonl"}""")]
    [InlineData("""{"session_id":"s-1","cwd":"SECRET-MARKER""")]
    [InlineData("SECRET-MARKER")]
    public async Task UnusablePayload_ErrorMessage_NeverRepeatsThePayload(string json)
    {
        using var payload = ClaudeCodePayloads.FromText(json);

        var result = await ReadAsync("stop", payload);

        Assert.DoesNotContain("SECRET-MARKER", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', result.Error.Message);
    }

    [Fact]
    public async Task ReadingThePayload_StopsWhenCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        using var payload = ClaudeCodePayloads.Minimal();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ClaudeCodeHookAdapter().ReadRequestAsync("stop", payload, ProcessFolder, cancelled.Token));
    }

    private static Stream WithFields(string fields) =>
        ClaudeCodePayloads.FromText(ClaudeCodePayloads.MinimalJson[..^1] + "," + fields + "}");

    private static string Nested(int depth) => new StringBuilder().Insert(0, "[", depth).Insert(depth, "]", depth).ToString();

    private static Task<Result<HookRequest>> ReadAsync(string hookEvent, Stream payload) =>
        new ClaudeCodeHookAdapter().ReadRequestAsync(hookEvent, payload, ProcessFolder, Token);

    private static async Task<AgentHookRequest> ReadRequestAsync(string hookEvent, Stream payload)
    {
        var result = await ReadAsync(hookEvent, payload);
        Assert.True(result.IsSuccess, result.IsSuccess ? "" : result.Error.Message);
        return Assert.IsType<AgentHookRequest>(result.Value);
    }
}

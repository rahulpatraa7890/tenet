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
    private const string FixtureTranscript =
        @"C:\Users\<USER>\.claude\projects\C--Users-<USER>-AppData-Local-Temp-claude-<HASH>-<UUID>-scratchpad-cc-capture-proj\<UUID>.jsonl";

    // The model-switch capture (2026-11-26): ids replaced by fixed placeholder UUIDs, the user name by "user".
    private const string ModelSwitchSessionId = "00000000-0000-4000-8000-000000000001";
    private const string ModelSwitchTranscript =
        @"C:\Users\user\.claude\projects\C--Users-user-AppData-Local-Temp-cc-modelswitch-proj\00000000-0000-4000-8000-000000000001.jsonl";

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
        """{"transcript_path":"/work/t.jsonl","cwd":{cwd}}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl"}""",
        """{"session_id":"","transcript_path":"/work/t.jsonl","cwd":{cwd}}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":"  "}""",
        """{"session_id":7,"transcript_path":"/work/t.jsonl","cwd":{cwd}}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":null}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":{"path":{cwd}}}""",
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":{cwd},"x":""" + Nested(100) + "}",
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

        // The edit a PostToolUse payload reports is read in ClaudeCodeEditTests.
        Assert.Equal(
            new AgentHookRequest(expected, ClaudeCodeHookFixtures.Cwd, AiTool.ClaudeCode, FixtureSessionId, FixtureTranscript, Model: null),
            Assert.IsType<AgentHookRequest>(result.Value) with { Edit = null });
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

    // The real PostModelSwitch payload of an interactive /model switch (owner capture 2026-11-26, T1.13): to_model is the
    // full id; requested_model, source, pricing and the other new fields are ignored.
    [Fact]
    public async Task FR13_RealModelSwitch_YieldsTheModelSwitchedTo()
    {
        using var payload = ClaudeCodePayloads.Fixture("PostModelSwitch.json");

        var request = await ReadRequestAsync("model-switch", payload);

        Assert.Equal(
            new AgentHookRequest(
                HookEvent.ModelSwitch, ClaudeCodeHookFixtures.ModelSwitchCwd, AiTool.ClaudeCode, ModelSwitchSessionId, ModelSwitchTranscript, "claude-fable-5-2"),
            request);
    }

    // The same capture's SessionStart named the model (the T0.8 one did not), and its Stop names none.
    [Theory]
    [InlineData("SessionStart-with-model.json", "session-start", HookEvent.SessionStart, "claude-sonnet-5-5")]
    [InlineData("Stop-after-model-switch.json", "stop", HookEvent.Stop, null)]
    public async Task FR13_RealModelSwitchCapture_OtherEvents(string fixture, string hookEvent, HookEvent expected, string? model)
    {
        using var payload = ClaudeCodePayloads.Fixture(fixture);

        var request = await ReadRequestAsync(hookEvent, payload);

        Assert.Equal(
            new AgentHookRequest(expected, ClaudeCodeHookFixtures.ModelSwitchCwd, AiTool.ClaudeCode, ModelSwitchSessionId, ModelSwitchTranscript, model),
            request);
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
    [InlineData("""{"session_id":"s-1","cwd":{cwd}}""")]
    [InlineData("""{"session_id":"s-1","transcript_path":null,"cwd":{cwd}}""")]
    [InlineData("""{"session_id":"s-1","transcript_path":"","cwd":{cwd}}""")]
    [InlineData("""{"session_id":"s-1","transcript_path":5,"cwd":{cwd}}""")]
    public async Task PayloadWithoutATranscriptPath_IsRead_WithNoTranscript(string json)
    {
        using var payload = ClaudeCodePayloads.FromText(ClaudeCodePayloads.WithCwd(json));

        var request = await ReadRequestAsync("post-tool-use", payload);

        Assert.Equal(new AgentHookRequest(HookEvent.PostToolUse, ClaudeCodePayloads.Cwd, AiTool.ClaudeCode, "s-1", null, null), request);
    }

    [Fact]
    public async Task Request_UsesThePayloadsCwd_NotTheProcessFolder()
    {
        using var payload = ClaudeCodePayloads.Minimal();

        var request = await ReadRequestAsync("stop", payload);

        Assert.Equal(ClaudeCodePayloads.Cwd, request.WorkingDirectory);
    }

    [Theory]
    [MemberData(nameof(UnusablePayloads))]
    public async Task UnusablePayload_IsAnExpectedFailure(string json)
    {
        using var payload = ClaudeCodePayloads.FromText(ClaudeCodePayloads.WithCwd(json));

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
        byte[] json = [.. "{\"session_id\":\"a"u8, .. badBytes, .. "\",\"cwd\":"u8, .. Encoding.UTF8.GetBytes(ClaudeCodeHookFixtures.JsonString(ClaudeCodePayloads.Cwd)), .. "}"u8];
        using var payload = new MemoryStream(json);

        var result = await ReadAsync("stop", payload);

        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
    }

    [Fact]
    public async Task SessionIdWithALoneSurrogate_IsAnExpectedFailure()
    {
        using var payload = ClaudeCodePayloads.FromText(ClaudeCodePayloads.WithCwd("""{"session_id":"a\ud800b","cwd":{cwd}}"""));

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
        using var payload = ClaudeCodePayloads.FromText(ClaudeCodePayloads.WithCwd(json));

        var result = await ReadAsync("stop", payload);

        Assert.DoesNotContain("SECRET-MARKER", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', result.Error.Message);
    }

    // Owner decision (T1.11 review): the repository is found from cwd, so a cwd that is not a fully qualified path would
    // be resolved against Tenet's own folder; such a payload is invalid and the hook fails open.
    [Theory]
    [InlineData("work/demo")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("~/demo")]
    [InlineData(@"\work\demo")]
    [InlineData("C:work")]
    public async Task CwdThatIsNotAFullyQualifiedPath_IsAnExpectedFailure(string cwd)
    {
        var json = ClaudeCodePayloads.MinimalTemplate.Replace(
            ClaudeCodePayloads.CwdPlaceholder, ClaudeCodeHookFixtures.JsonString(cwd), StringComparison.Ordinal);
        using var payload = ClaudeCodePayloads.FromText(json);

        var result = await ReadAsync("stop", payload);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
    }

    // Some shells write a UTF-8 byte order mark first when they pipe text to a program (Windows PowerShell 5.1 does).
    [Fact]
    public async Task PayloadWithAUtf8ByteOrderMark_IsRead()
    {
        byte[] json = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(ClaudeCodePayloads.MinimalJson)];
        using var payload = new MemoryStream(json);

        var request = await ReadRequestAsync("stop", payload);

        Assert.Equal("s-1", request.SessionId);
    }

    // Owner decision (SPEC.md §3.3): hook stdin is capped at 64 MiB.
    [Fact]
    public void PayloadCap_Is64MiB() => Assert.Equal(64 * 1024 * 1024, ClaudeCodeHookAdapter.MaxPayloadBytes);

    [Fact]
    public async Task PayloadOfExactlyTheCap_IsRead()
    {
        var json = ClaudeCodePayloads.MinimalJson;
        using var payload = ClaudeCodePayloads.FromText(json + new string(' ', 100));
        var adapter = new ClaudeCodeHookAdapter(maxPayloadBytes: Encoding.UTF8.GetByteCount(json) + 100);

        var result = await adapter.ReadRequestAsync("stop", payload, ProcessFolder, Token);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task PayloadOverTheCap_IsAnExpectedFailure_ReadOnlyUpToTheCap()
    {
        var json = ClaudeCodePayloads.MinimalJson;
        var cap = Encoding.UTF8.GetByteCount(json) + 100;
        using var payload = new CountingStream(Encoding.UTF8.GetBytes(json + new string(' ', 10_000)));
        var adapter = new ClaudeCodeHookAdapter(maxPayloadBytes: cap);

        var result = await adapter.ReadRequestAsync("stop", payload, ProcessFolder, Token);

        Assert.Equal(ErrorCode.HookPayloadInvalid, result.Error.Code);
        Assert.Contains("larger than", result.Error.Message, StringComparison.Ordinal);
        // The read stops soon after the cap instead of taking in the whole (possibly endless) stream.
        Assert.True(payload.BytesRead <= cap + 1, $"read {payload.BytesRead} bytes with a cap of {cap}");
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

    // SPEC.md §4.2: only PostToolUse reports violations to the model (exit 2). Exit 2 at SessionStart, a model switch or
    // Stop would block Claude Code (at Stop it keeps the model working), so these events never use it.
    [Theory]
    [InlineData("post-tool-use", 2)]
    [InlineData("session-start", 0)]
    [InlineData("model-switch", 0)]
    [InlineData("stop", 0)]
    public async Task Violations_UseExit2_OnlyAtPostToolUse(string hookEvent, int expectedExitCode)
    {
        using var payload = ClaudeCodePayloads.Minimal();
        var adapter = new ClaudeCodeHookAdapter();
        var request = (await adapter.ReadRequestAsync(hookEvent, payload, ProcessFolder, Token)).Value;

        var output = adapter.WriteResponse(request, HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: true));

        Assert.Equal(expectedExitCode, output.ExitCode);
    }

    // SPEC.md §4.2 (DECISIONS W4-f T4.6-4): notes for the developer are never shown to the model.
    [Fact]
    public async Task FR11_DeveloperNotes_AreNeverShownToTheModel()
    {
        using var payload = ClaudeCodePayloads.Minimal();
        var adapter = new ClaudeCodeHookAdapter();
        var request = (await adapter.ReadRequestAsync("post-tool-use", payload, ProcessFolder, Token)).Value;

        var violations = adapter.WriteResponse(request, HookResponse.Violations("tenet: 1 rule broken\n", false).WithDeveloperNotes("tenet: a note\n"));
        var notesOnly = adapter.WriteResponse(request, HookResponse.Nothing.WithDeveloperNotes("tenet: a note\n"));

        Assert.Equal(new HookOutput(2, "", "tenet: 1 rule broken\n"), violations);
        Assert.Equal(new HookOutput(0, "", ""), notesOnly);
    }

    // The real PreToolUse payload of spike T0.8: a Bash call whose command skips hooks (SPEC.md §3.1, §7.16).
    [Fact]
    public async Task FR21_RealPreToolUsePayload_YieldsTheShellCommand()
    {
        using var payload = ClaudeCodePayloads.Fixture("PreToolUse.json");

        var request = await ReadRequestAsync("pre-tool-use", payload);

        Assert.Equal(
            new AgentHookRequest(HookEvent.PreToolUse, ClaudeCodeHookFixtures.Cwd, AiTool.ClaudeCode, FixtureSessionId, FixtureTranscript, Model: null)
            {
                ShellCommand = "git add notes.txt && git commit --no-verify -m test",
            },
            request);
    }

    // DECISIONS T4.7-3: the PowerShell tool's command, marked as PowerShell text.
    [Fact]
    public async Task FR21_APowerShellCall_YieldsTheShellCommand_AsPowerShell()
    {
        using var payload = WithFields("\"tool_name\":\"PowerShell\",\"tool_input\":{\"command\":\"git commit -n\"}");

        var request = await ReadRequestAsync("pre-tool-use", payload);

        Assert.Equal(("git commit -n", ShellSyntax.PowerShell), (request.ShellCommand, request.ShellSyntax));
    }

    // Only a Bash or PowerShell call carries a shell command; any other tool, or a command of another kind, gives none (no failure).
    [Theory]
    [InlineData("\"tool_name\":\"Write\",\"tool_input\":{\"file_path\":\"a.ts\",\"command\":\"git commit -n\"}")]
    [InlineData("\"tool_name\":\"powershell\",\"tool_input\":{\"command\":\"git commit -n\"}")]
    [InlineData("\"tool_name\":\"PowerShell\",\"tool_input\":{\"command\":42}")]
    [InlineData("\"tool_name\":\"bash\",\"tool_input\":{\"command\":\"git commit -n\"}")]
    [InlineData("\"tool_input\":{\"command\":\"git commit -n\"}")]
    [InlineData("\"tool_name\":\"Bash\"")]
    [InlineData("\"tool_name\":\"Bash\",\"tool_input\":\"git commit -n\"")]
    [InlineData("\"tool_name\":\"Bash\",\"tool_input\":{\"command\":42}")]
    [InlineData("\"tool_name\":\"Bash\",\"tool_input\":{\"command\":null}")]
    [InlineData("\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"\"}")]
    [InlineData("\"tool_name\":7,\"tool_input\":{\"command\":\"git commit -n\"}")]
    public async Task PreToolUse_WithoutAShellToolCommand_HasNoShellCommand(string fields)
    {
        using var payload = WithFields(fields);

        var request = await ReadRequestAsync("pre-tool-use", payload);

        Assert.Null(request.ShellCommand);
    }

    // The command is read only at PreToolUse; the other events never carry one.
    [Theory]
    [InlineData("post-tool-use")]
    [InlineData("session-start")]
    [InlineData("stop")]
    public async Task ShellCommand_IsReadOnlyAtPreToolUse(string hookEvent)
    {
        using var payload = WithFields("\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"git commit -n\"}");

        var request = await ReadRequestAsync(hookEvent, payload);

        Assert.Null(request.ShellCommand);
    }

    // SPEC.md §3.2: PreToolUse denies a tool call with exit 0 and the JSON deny response on stdout; the reason reaches the model.
    [Fact]
    public async Task FR21_Denial_AtPreToolUse_IsTheJsonDenyResponse_WithExitZero()
    {
        var output = await WriteAsync("pre-tool-use", HookResponse.Deny("tenet: do not skip hooks. Fix the reported violations, or ask the developer."));

        Assert.Equal(0, output.ExitCode);
        Assert.Equal("", output.StandardError);
        Assert.Equal(
            "{\"hookSpecificOutput\":{\"hookEventName\":\"PreToolUse\",\"permissionDecision\":\"deny\","
            + "\"permissionDecisionReason\":\"tenet: do not skip hooks. Fix the reported violations, or ask the developer.\"}}\n",
            output.StandardOutput);
    }

    // A denial and notes for the developer are kept apart: the notes neither replace the denial nor reach the model.
    [Fact]
    public async Task FR21_Denial_WithDeveloperNotes_IsStillOnlyTheDenial()
    {
        var denial = HookResponse.Deny("tenet: do not skip hooks.");

        var output = await WriteAsync("pre-tool-use", denial.WithDeveloperNotes("tenet: a note\n"));

        Assert.Equal(await WriteAsync("pre-tool-use", denial), output);
        Assert.Contains("\"deny\"", output.StandardOutput, StringComparison.Ordinal);
    }

    // Each event carries only what its work reads (SPEC.md §3.1): an edit about to run is not a checked edit.
    [Fact]
    public async Task PreToolUse_OfAnEdit_CarriesNoEditAndNoShellCommand()
    {
        using var payload = WithFields("\"tool_name\":\"Write\",\"tool_input\":{\"file_path\":\"a.ts\",\"content\":\"x\"}");

        var request = await ReadRequestAsync("pre-tool-use", payload);

        Assert.Null(request.Edit);
        Assert.Null(request.ShellCommand);
    }

    // The reason is JSON-escaped, so it can never end the string or add a member to the response.
    [Fact]
    public async Task Denial_Reason_IsEscapedInTheJson()
    {
        const string Reason = "tenet: \"quoted\", back\\slash,\nnew line, \u001b[31m and \u2028";

        var output = await WriteAsync("pre-tool-use", HookResponse.Deny(Reason));

        using var json = System.Text.Json.JsonDocument.Parse(output.StandardOutput);
        var specific = json.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal(Reason, specific.GetProperty("permissionDecisionReason").GetString());
        Assert.Equal(3, specific.EnumerateObject().Count());
        Assert.Single(json.RootElement.EnumerateObject());
    }

    // A denial only exists at PreToolUse; at any other event it would mean nothing to Claude Code, so nothing is written.
    [Theory]
    [InlineData("post-tool-use")]
    [InlineData("session-start")]
    [InlineData("model-switch")]
    [InlineData("stop")]
    public async Task Denial_AtAnotherEvent_ExitsZero_WithNoOutput(string hookEvent)
    {
        var output = await WriteAsync(hookEvent, HookResponse.Deny("tenet: do not skip hooks."));

        Assert.Equal(new HookOutput(0, "", ""), output);
    }

    // SPEC.md §4.2: PreToolUse reports no violations (exit 2 there would deny the tool call).
    [Fact]
    public async Task Violations_AtPreToolUse_ExitZero_WithNoOutput()
    {
        var output = await WriteAsync("pre-tool-use", HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: true));

        Assert.Equal(new HookOutput(0, "", ""), output);
    }

    private static async Task<HookOutput> WriteAsync(string hookEvent, HookResponse response)
    {
        using var payload = ClaudeCodePayloads.Minimal();
        var adapter = new ClaudeCodeHookAdapter();
        var request = (await adapter.ReadRequestAsync(hookEvent, payload, ProcessFolder, Token)).Value;
        return adapter.WriteResponse(request, response);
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

    /// <summary>A stream that counts the bytes it hands out (MemoryStream's async reads go through these two).</summary>
    private sealed class CountingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public long BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) => Count(base.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Count(base.Read(buffer));

        private int Count(int read)
        {
            BytesRead += read;
            return read;
        }
    }
}

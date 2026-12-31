using System.Buffers;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.ClaudeCode;

/// <summary>
/// Claude Code's hooks (SPEC.md §3.2, confirmed in spike T0.8): the payload is JSON on stdin; at PostToolUse exit 2 shows
/// stderr to the model; any other non-zero exit is a non-blocking error shown to the user (R-PAT-2). The payload is read
/// tolerantly with <see cref="JsonDocument"/> (R-AOT-3), because its fields change between Claude Code versions.
/// </summary>
public sealed class ClaudeCodeHookAdapter : IHookAdapter
{
    /// <summary>The largest hook payload read from stdin (64 MiB, SPEC.md §3.3); a larger one is invalid.</summary>
    public const int MaxPayloadBytes = 64 * 1024 * 1024;

    // SPEC.md §4.2: exit 2 is Claude Code's "tell the model" channel; exit 1 is a non-blocking error (fail open).
    private const int ShowToModelExitCode = 2;
    private const int NonBlockingErrorExitCode = 1;

    // The tools whose calls run a shell command, and how it is written (SPEC.md §3.1, DECISIONS T4.7-3); the names are
    // compared exactly, as Claude Code sends them.
    private static readonly FrozenDictionary<string, ShellSyntax> ShellTools =
        new Dictionary<string, ShellSyntax>(StringComparer.Ordinal)
        {
            ["Bash"] = ShellSyntax.Posix,
            ["PowerShell"] = ShellSyntax.PowerShell,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    // The event words of `tenet hook claude-code <event>` (SPEC.md §3.1), and where each event's payload names a model
    // (SPEC.md §7.9): SessionStart sometimes has `model`, PostModelSwitch has `to_model`; the others have none.
    private static readonly FrozenDictionary<string, (HookEvent Event, string? ModelField)> Events =
        new Dictionary<string, (HookEvent, string?)>(StringComparer.Ordinal)
        {
            ["session-start"] = (HookEvent.SessionStart, "model"),
            ["model-switch"] = (HookEvent.ModelSwitch, "to_model"),
            ["pre-tool-use"] = (HookEvent.PreToolUse, null),
            ["post-tool-use"] = (HookEvent.PostToolUse, null),
            ["stop"] = (HookEvent.Stop, null),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    // SPEC.md §4.2: only PostToolUse reports violations to the model. Exit 2 elsewhere would block Claude Code (at Stop
    // it would keep the model working), so the other events never show them.
    private static readonly FrozenSet<HookEvent> ReportingEvents = new[] { HookEvent.PostToolUse }.ToFrozenSet();

    private readonly int maxPayloadBytes;

    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];

    /// <summary>Creates an adapter that reads payloads of up to <see cref="MaxPayloadBytes"/>.</summary>
    public ClaudeCodeHookAdapter()
        : this(MaxPayloadBytes)
    {
    }

    internal ClaudeCodeHookAdapter(int maxPayloadBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPayloadBytes);
        this.maxPayloadBytes = maxPayloadBytes;
    }

    /// <inheritdoc />
    public string Tool => HookToolName.ClaudeCode;

    /// <inheritdoc />
    public async Task<Result<HookRequest>> ReadRequestAsync(
        string hookEvent,
        Stream payload,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hookEvent);
        ArgumentNullException.ThrowIfNull(payload);

        if (!Events.TryGetValue(hookEvent, out var known))
        {
            return Failure(ErrorCode.HookEventUnknown, "Claude Code has no hook event of that name.");
        }

        var bytes = await BoundedPayload.ReadAsync(payload, maxPayloadBytes, cancellationToken).ConfigureAwait(false);
        if (bytes is not { } json)
        {
            return Failure(ErrorCode.HookPayloadInvalid, $"the Claude Code hook payload is larger than {maxPayloadBytes} bytes.");
        }

        // Some shells write a UTF-8 byte order mark before piped text (Windows PowerShell 5.1); JSON text has none.
        if (json.Span.StartsWith(Utf8ByteOrderMark))
        {
            json = json[Utf8ByteOrderMark.Length..];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            // The parser's message can quote the payload, which may hold a secret (R-ERR-5); only a fixed text is used.
            return Failure(ErrorCode.HookPayloadInvalid, "the Claude Code hook payload is not valid JSON.");
        }

        using (document)
        {
            return Read(document.RootElement, known.Event, known.ModelField);
        }
    }

    /// <inheritdoc />
    public HookOutput WriteResponse(HookRequest request, HookResponse response)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(response);

        // SPEC.md §3.2: PreToolUse denies the tool call with exit 0 and the JSON deny response; the reason reaches the model.
        if (response.DenyReason is { } reason && request.Event == HookEvent.PreToolUse)
        {
            return new HookOutput(0, DenyJson(reason), "");
        }

        // Warn and block violations alike go to the model; the edit has already happened (SPEC.md §4.2).
        return response.ViolationMessage is { } message && ReportingEvents.Contains(request.Event)
            ? new HookOutput(ShowToModelExitCode, "", message)
            : new HookOutput(0, "", "");
    }

    /// <inheritdoc />
    public HookOutput FailOpen(string warning) => new(NonBlockingErrorExitCode, "", HookWarning.OneLine(warning));

    // {"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":"…"}},
    // written with Utf8JsonWriter (R-AOT-3), so the reason is always escaped and can never end the string or add a member.
    private static string DenyJson(string reason)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("hookSpecificOutput");
            writer.WriteString("hookEventName", "PreToolUse");
            writer.WriteString("permissionDecision", "deny");
            writer.WriteString("permissionDecisionReason", reason);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n";
    }

    private static Result<HookRequest> Read(JsonElement root, HookEvent hookEvent, string? modelField)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Failure(ErrorCode.HookPayloadInvalid, "the Claude Code hook payload is not a JSON object.");
        }

        var sessionId = TextOf(root, "session_id");
        var cwd = TextOf(root, "cwd");
        if (sessionId is null || cwd is null)
        {
            return Failure(ErrorCode.HookPayloadInvalid, "the Claude Code hook payload has no usable session_id or cwd.");
        }

        // The repository is found from cwd (SPEC.md §7.1); a relative one would be resolved against Tenet's own folder.
        if (!Path.IsPathFullyQualified(cwd))
        {
            return Failure(ErrorCode.HookPayloadInvalid, "the cwd of the Claude Code hook payload is not a fully qualified path.");
        }

        // A missing transcript is normal (SPEC.md §7.1 step 3): capture skips it, and the rest of the hook still runs.
        var transcriptPath = TextOf(root, "transcript_path");
        var model = modelField is null ? null : TextOf(root, modelField);

        // Only PostToolUse checks an edit, and only PreToolUse judges a shell command (SPEC.md §3.1); the other events carry
        // neither.
        var edit = hookEvent == HookEvent.PostToolUse ? ClaudeCodeEditReader.Read(root) : null;
        var request = new AgentHookRequest(hookEvent, cwd, AiTool.ClaudeCode, sessionId, transcriptPath, model, edit);
        return Result<HookRequest>.Success(hookEvent == HookEvent.PreToolUse ? WithShellCommand(request, root) : request);
    }

    /// <summary>
    /// The request with the <c>tool_input.command</c> of a <c>Bash</c> or <c>PowerShell</c> tool call (SPEC.md §7.16); as it
    /// was for any other tool, or when the command is absent, not a string or blank. It is only read, never run (R-SEC-9).
    /// </summary>
    private static AgentHookRequest WithShellCommand(AgentHookRequest request, JsonElement root) =>
        TextOf(root, "tool_name") is { } tool
        && ShellTools.TryGetValue(tool, out var syntax)
        && root.TryGetProperty("tool_input", out var input)
        && input.ValueKind == JsonValueKind.Object
            ? request with { ShellCommand = TextOf(input, "command"), ShellSyntax = syntax }
            : request;

    /// <summary>The text of a string property, or null when it is absent, not a string, blank or cannot be decoded.</summary>
    private static string? TextOf(JsonElement root, string name)
    {
        string? text;
        try
        {
            if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            text = value.GetString();
        }
        catch (InvalidOperationException)
        {
            // Invalid UTF-8 or a lone surrogate escape in a name or value: JsonDocument accepted the bytes, but they are
            // not text. Only this decoding failure throws here, because root is an object and value a string.
            return null;
        }

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static Result<HookRequest> Failure(ErrorCode code, string message) =>
        Result<HookRequest>.Failure(new Error(code, message));
}

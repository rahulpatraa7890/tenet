using System.Collections.Frozen;
using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.ClaudeCode;

/// <summary>
/// Claude Code's hooks (SPEC.md §3.2, confirmed in spike T0.8): the payload is JSON on stdin; exit 2 shows stderr to the
/// model; any other non-zero exit is a non-blocking error shown to the user (R-PAT-2). The payload is read tolerantly
/// with <see cref="JsonDocument"/> (R-AOT-3), because its fields change between Claude Code versions.
/// </summary>
public sealed class ClaudeCodeHookAdapter : IHookAdapter
{
    // SPEC.md §4.2: exit 2 is Claude Code's "tell the model" channel; exit 1 is a non-blocking error (fail open).
    private const int ShowToModelExitCode = 2;
    private const int NonBlockingErrorExitCode = 1;

    // The event words of `tenet hook claude-code <event>` (SPEC.md §3.1), and where each event's payload names a model
    // (SPEC.md §7.9): SessionStart sometimes has `model`, PostModelSwitch has `to_model`; the others have none.
    private static readonly FrozenDictionary<string, (HookEvent Event, string? ModelField)> Events =
        new Dictionary<string, (HookEvent, string?)>(StringComparer.Ordinal)
        {
            ["session-start"] = (HookEvent.SessionStart, "model"),
            ["model-switch"] = (HookEvent.ModelSwitch, "to_model"),
            ["post-tool-use"] = (HookEvent.PostToolUse, null),
            ["stop"] = (HookEvent.Stop, null),
        }.ToFrozenDictionary(StringComparer.Ordinal);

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

        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(payload, default, cancellationToken).ConfigureAwait(false);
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
    public HookOutput WriteResponse(HookResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        // Warn and block violations alike go to the model; the edit has already happened (SPEC.md §4.2).
        return response.ViolationMessage is { } message
            ? new HookOutput(ShowToModelExitCode, "", message)
            : new HookOutput(0, "", "");
    }

    /// <inheritdoc />
    public HookOutput FailOpen(string warning) => new(NonBlockingErrorExitCode, "", HookWarning.OneLine(warning));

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

        // A missing transcript is normal (SPEC.md §7.1 step 3): capture skips it, and the rest of the hook still runs.
        var transcriptPath = TextOf(root, "transcript_path");
        var model = modelField is null ? null : TextOf(root, modelField);

        return Result<HookRequest>.Success(
            new AgentHookRequest(hookEvent, cwd, AiTool.ClaudeCode, sessionId, transcriptPath, model));
    }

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

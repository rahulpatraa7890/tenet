using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tenet.Core.Capture;
using Tenet.Core.Redaction;

namespace Tenet.Capture.Ingest;

/// <summary>
/// The <c>events.payload_json</c> of each event kind: a JSON object of that kind's fields, written with
/// <see cref="Utf8JsonWriter"/> (no reflection, R-AOT-3). Each field is redacted on its own first, so a secret is found
/// in its own text, line breaks and quotes included, before JSON escapes them (R-SEC-1).
/// </summary>
internal static class EventPayload
{
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The payload of a user message, AI message or tool call. Edits use the other overload.</summary>
    public static Redacted<string> Of(IRedactor redactor, TranscriptEvent transcriptEvent) => transcriptEvent switch
    {
        UserMessageEvent user => Write(redactor, json => json.WriteString("text", redactor.Redact(user.Text).Value)),
        AiMessageEvent ai => Write(redactor, json =>
        {
            json.WriteString("model", redactor.Redact(ai.Model).Value);
            json.WriteString("text", redactor.Redact(ai.Text).Value);
        }),
        ToolCallEvent call => Write(redactor, json =>
        {
            json.WriteString("model", redactor.Redact(call.Model).Value);
            json.WriteString("tool", redactor.Redact(call.ToolName).Value);
            json.WriteString("input", redactor.Redact(call.InputJson).Value);
        }),
        _ => throw new ArgumentException($"No payload for {transcriptEvent.GetType().Name}.", nameof(transcriptEvent)),
    };

    /// <summary>The payload of an edit, from its already redacted fields.</summary>
    public static Redacted<string> Of(IRedactor redactor, RedactedEdit edit) => Write(redactor, json =>
    {
        json.WriteString("model", edit.Model.Value);
        json.WriteString("tool", edit.ToolName.Value);
        json.WriteString("file", edit.File.Value);
        json.WriteString("replaced", edit.ReplacedText?.Value);
        json.WriteString("written", edit.WrittenText.Value);
    });

    // The finished JSON goes through the redactor once more: only the redactor makes a Redacted value, and the fields
    // in it are already redacted, so this pass finds nothing new in them.
    private static Redacted<string> Write(IRedactor redactor, Action<Utf8JsonWriter> writeFields)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, Options))
        {
            json.WriteStartObject();
            writeFields(json);
            json.WriteEndObject();
        }

        return redactor.Redact(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }
}

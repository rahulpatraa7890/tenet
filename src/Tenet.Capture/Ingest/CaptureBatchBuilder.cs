using System.Security.Cryptography;
using System.Text;
using Tenet.Core.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Capture.Ingest;

/// <summary>
/// The redact step of ingest (R-PAT-6; SPEC.md §7.1 step 6): turns parsed lines into the records of one capture batch.
/// Every text field is redacted before it is placed in a record (R-SEC-1). Each event is keyed by the byte offset of
/// its line and its place in that line (seq). An edit inside the repository also gives an AI edit with the same key;
/// an edit outside it is kept only as a tool call without its path.
/// </summary>
internal static class CaptureBatchBuilder
{
    public static CaptureBatch Build(
        IRedactor redactor, string repoRoot, string sessionId, long readOffset, TranscriptParseResult parsed, AiEditSource source)
    {
        var events = new List<NewEvent>();
        var aiEdits = new List<NewAiEdit>();
        foreach (var line in parsed.Lines)
        {
            for (var seq = 0; seq < line.Events.Count; seq++)
            {
                var transcriptEvent = line.Events[seq];
                if (transcriptEvent is AiEditEvent edit && RepoRelativePath.Of(repoRoot, edit.FilePath) is { } file)
                {
                    var redacted = RedactedEdit.Of(redactor, file, edit);
                    events.Add(new NewEvent(
                        sessionId, line.LineOffset, seq, edit.Timestamp, EventKind.Edit, redacted.File, EventPayload.Edit(redacted)));
                    aiEdits.Add(new NewAiEdit(
                        sessionId, line.LineOffset, seq, redacted.Model, redacted.File, BeforeHash(redacted.ReplacedText),
                        redacted.WrittenText, edit.Timestamp, source));
                }
                else
                {
                    var (kind, payload) = Payload(redactor, transcriptEvent);
                    events.Add(new NewEvent(sessionId, line.LineOffset, seq, transcriptEvent.Timestamp, kind, null, payload));
                }
            }
        }

        return new CaptureBatch(sessionId, readOffset, parsed.NextOffset, events, aiEdits);
    }

    // The four event records of Core/Capture are a closed set, matching the kinds the events table allows.
    private static (EventKind Kind, Redacted<string> Payload) Payload(IRedactor redactor, TranscriptEvent transcriptEvent) =>
        transcriptEvent switch
        {
            UserMessageEvent user => (EventKind.UserMessage, EventPayload.UserMessage(redactor, user)),
            AiMessageEvent ai => (EventKind.AiMessage, EventPayload.AiMessage(redactor, ai)),
            ToolCallEvent call => (EventKind.ToolCall, EventPayload.ToolCall(redactor, call)),
            AiEditEvent outside => (EventKind.ToolCall, EventPayload.OutsideEdit(redactor, outside)),
            _ => throw new ArgumentException($"No payload for {transcriptEvent.GetType().Name}.", nameof(transcriptEvent)),
        };

    // A bare lowercase SHA-256 of the replaced text as stored (redacted), so the hash never stands for a secret the
    // database does not hold, and silent-correction matching hashes redacted text too (SPEC.md §7.1 step 6). Null for
    // a whole-file write.
    private static string? BeforeHash(Redacted<string>? replacedText) =>
        replacedText is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(replacedText.Value)));
}

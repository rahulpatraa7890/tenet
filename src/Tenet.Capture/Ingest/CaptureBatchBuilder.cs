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
/// its line and its place in that line (seq); an edit also gives an AI edit with the same key.
/// </summary>
internal static class CaptureBatchBuilder
{
    public static CaptureBatch Build(IRedactor redactor, string repoRoot, string sessionId, long readOffset, TranscriptParseResult parsed)
    {
        var events = new List<NewEvent>();
        var aiEdits = new List<NewAiEdit>();
        foreach (var line in parsed.Lines)
        {
            for (var seq = 0; seq < line.Events.Count; seq++)
            {
                var transcriptEvent = line.Events[seq];
                if (transcriptEvent is AiEditEvent edit)
                {
                    var redacted = RedactedEdit.Of(redactor, repoRoot, edit);
                    events.Add(new NewEvent(
                        sessionId, line.LineOffset, seq, edit.Timestamp, edit.Kind, redacted.File, EventPayload.Of(redactor, redacted)));
                    aiEdits.Add(new NewAiEdit(
                        sessionId, line.LineOffset, seq, redacted.Model, redacted.File, BeforeHash(redacted.ReplacedText),
                        redacted.WrittenText, edit.Timestamp, AiEditSource.Live));
                }
                else
                {
                    events.Add(new NewEvent(
                        sessionId, line.LineOffset, seq, transcriptEvent.Timestamp, transcriptEvent.Kind, null,
                        EventPayload.Of(redactor, transcriptEvent)));
                }
            }
        }

        return new CaptureBatch(sessionId, readOffset, parsed.NextOffset, events, aiEdits);
    }

    // A bare lowercase SHA-256 of the replaced text as stored (redacted), so the hash never stands for a secret the
    // database does not hold; null for a whole-file write.
    private static string? BeforeHash(Redacted<string>? replacedText) =>
        replacedText is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(replacedText.Value)));
}

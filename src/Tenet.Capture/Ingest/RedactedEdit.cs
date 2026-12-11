using Tenet.Core.Capture;
using Tenet.Core.Redaction;

namespace Tenet.Capture.Ingest;

/// <summary>
/// The fields of an AI edit inside the repository, each redacted once (R-SEC-1), shared by its event payload and its
/// AI edit row. The file is repo-relative (R-CODE-10). <paramref name="ReplaceAll"/> is a flag, not text, so it is kept
/// as it is (DECISIONS P2-2c).
/// </summary>
internal sealed record RedactedEdit(
    Redacted<string> Model,
    Redacted<string> ToolName,
    Redacted<string> File,
    Redacted<string>? ReplacedText,
    Redacted<string> WrittenText,
    bool ReplaceAll)
{
    public static RedactedEdit Of(IRedactor redactor, string repoRelativeFile, AiEditEvent edit) => new(
        redactor.Redact(edit.Model),
        redactor.Redact(edit.ToolName),
        redactor.Redact(repoRelativeFile),
        edit.ReplacedText is null ? null : redactor.Redact(edit.ReplacedText),
        redactor.Redact(edit.WrittenText),
        edit.ReplaceAll);
}

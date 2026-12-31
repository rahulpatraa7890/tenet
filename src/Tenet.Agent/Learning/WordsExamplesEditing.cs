using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>
/// The edit in <c>$EDITOR</c> of the examples of a rule stated in words, before the developer confirms them (SPEC.md
/// §7.17 step 3; DECISIONS P3-11 a, i): the examples go into the document, the developer edits it through T3.9's editor
/// launcher (<see cref="ITextEditor"/>, DECISIONS P3-9), and the saved values are redacted (R-SEC-1). An example that
/// equals one of the same kind before the edit keeps that one's source; any other example is the developer's. The limits
/// of the values are checked by the run after the confirmation (DECISIONS P3-11 p, t). Nothing is stored here.
/// </summary>
public sealed class WordsExamplesEditing
{
    private readonly ITextEditor editor;
    private readonly IWordsExamplesDocument document;
    private readonly IRedactor redactor;

    /// <summary>Creates the edit over the editor launcher, the examples document and the repository's redactor.</summary>
    public WordsExamplesEditing(ITextEditor editor, IWordsExamplesDocument document, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(redactor);
        this.editor = editor;
        this.document = document;
        this.redactor = redactor;
    }

    /// <summary>
    /// The examples after the developer edited <paramref name="current"/>, or null when the file was saved unchanged.
    /// Fails with the editor's error (EditorUnavailable, EditorFailed, the temporary file's) or with the document's
    /// ExampleInvalid.
    /// </summary>
    public async Task<Result<WordsExamples?>> EditAsync(WordsExamples current, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        var text = document.Write(current);
        var edited = await editor.EditAsync(text, cancellationToken).ConfigureAwait(false);
        if (!edited.IsSuccess)
        {
            return Result<WordsExamples?>.Failure(edited.Error);
        }

        if (edited.Value == text)
        {
            return Result<WordsExamples?>.Success(null);
        }

        var read = document.Read(edited.Value);
        return read.IsSuccess
            ? Result<WordsExamples?>.Success(Examples(current, read.Value))
            : Result<WordsExamples?>.Failure(read.Error);
    }

    private WordsExamples Examples(WordsExamples current, WordsExamplesEdit edit) => new(
        redactor.Redact(edit.Language).Value,
        [.. edit.Files.Select(redactor.Redact)],
        [.. Of(current, edit.Invalid, CandidateExampleKind.Invalid), .. Of(current, edit.Valid, CandidateExampleKind.Valid)]);

    // DECISIONS P3-11 (i): an LLM example the developer edited is the developer's.
    private IEnumerable<NewCandidateExample> Of(WordsExamples current, IReadOnlyList<string> codes, CandidateExampleKind kind) =>
        codes.Select(redactor.Redact).Select(code => new NewCandidateExample(
            kind,
            code,
            current.Examples.FirstOrDefault(example => example.Kind == kind && example.Code.Value == code.Value)?.Source
                ?? CandidateExampleSource.Developer));
}

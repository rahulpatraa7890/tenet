using Tenet.Agent.Learning;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §7.17 step 3 (DECISIONS P3-11 a, i): the developer edits the proposed examples in $EDITOR before confirming.
// The edited values are redacted (R-SEC-1); an example the developer changed or added has the source developer, one left
// as it was keeps its source. An unchanged file changes nothing; the editor's and the document's failures are returned.
// The editor and the document are fakes (R-TEST-4).
public sealed class WordsExamplesEditingTests
{
    private const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";

    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private readonly FakeEditor editor = new();

    private static WordsExamples Proposed => new(
        "typescript",
        [Redactor.Redact("src/**/*.ts")],
        [
            new NewCandidateExample(CandidateExampleKind.Invalid, Redactor.Redact("db.query(1);"), CandidateExampleSource.Developer),
            new NewCandidateExample(CandidateExampleKind.Invalid, Redactor.Redact("db.exec(2);"), CandidateExampleSource.Llm),
            new NewCandidateExample(CandidateExampleKind.Valid, Redactor.Redact("orders.list();"), CandidateExampleSource.Llm),
        ]);

    [Fact]
    public async Task FR22_AnEdit_GivesTheEditedExamples_AndMarksChangedOnesAsTheDevelopers()
    {
        editor.Edit = _ => Result<string>.Success("javascript|lib/**/*.js|db.query(1);~db.exec(3);|orders.list();~repo.list();");

        var edited = await Editing().EditAsync(Proposed, Token);

        var examples = edited.Value!;
        Assert.Equal("javascript", examples.Language);
        Assert.Equal(["lib/**/*.js"], examples.Files.Select(glob => glob.Value));
        Assert.Equal(
            [
                (CandidateExampleKind.Invalid, "db.query(1);", CandidateExampleSource.Developer),
                (CandidateExampleKind.Invalid, "db.exec(3);", CandidateExampleSource.Developer),
                (CandidateExampleKind.Valid, "orders.list();", CandidateExampleSource.Llm),
                (CandidateExampleKind.Valid, "repo.list();", CandidateExampleSource.Developer),
            ],
            examples.Examples.Select(example => (example.Kind, example.Code.Value, example.Source)));
        Assert.Equal(["typescript|src/**/*.ts|db.query(1);~db.exec(2);|orders.list();"], editor.Opened);
    }

    // R-SEC-1: what the developer typed is redacted before it becomes an example, a glob or the language.
    [Fact]
    public async Task FR22_TheEditedValues_AreRedacted()
    {
        editor.Edit = _ => Result<string>.Success($"typescript|src/{Key}.ts|const k = \"{Key}\";|orders.list();");

        var examples = (await Editing().EditAsync(Proposed, Token)).Value!;

        Assert.DoesNotContain(Key, examples.Files[0].Value, StringComparison.Ordinal);
        Assert.All(examples.Examples, example => Assert.DoesNotContain(Key, example.Code.Value, StringComparison.Ordinal));
    }

    // SPEC.md §7.7 "Edit", reused: an unchanged file changes nothing.
    [Fact]
    public async Task FR22_AnUnchangedFile_IsNoEdit()
    {
        var edited = await Editing().EditAsync(Proposed, Token);

        Assert.True(edited.IsSuccess);
        Assert.Null(edited.Value);
    }

    [Theory]
    [InlineData(ErrorCode.EditorUnavailable)]
    [InlineData(ErrorCode.EditorFailed)]
    public async Task FR22_AnEditorFailure_IsReturned(ErrorCode code)
    {
        editor.Edit = _ => Result<string>.Failure(new Error(code, "no editor"));

        var edited = await Editing().EditAsync(Proposed, Token);

        Assert.Equal(code, edited.Error.Code);
    }

    [Fact]
    public async Task FR22_ADocumentThatDoesNotRead_IsExampleInvalid()
    {
        editor.Edit = _ => Result<string>.Success("not the document");

        var edited = await Editing().EditAsync(Proposed, Token);

        Assert.Equal(ErrorCode.ExampleInvalid, edited.Error.Code);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private WordsExamplesEditing Editing() => new(editor, new FakeDocument(), Redactor);

    private sealed class FakeEditor : ITextEditor
    {
        public Func<string, Result<string>> Edit { get; set; } = text => Result<string>.Success(text);

        public List<string> Opened { get; } = [];

        public Task<Result<string>> EditAsync(string text, CancellationToken cancellationToken)
        {
            Opened.Add(text);
            return Task.FromResult(Edit(text));
        }
    }

    // The document is "language|glob,glob|invalid~invalid|valid~valid"; anything else is ExampleInvalid.
    private sealed class FakeDocument : IWordsExamplesDocument
    {
        public string Write(WordsExamples examples) => string.Join(
            '|',
            examples.Language,
            string.Join(',', examples.Files.Select(glob => glob.Value)),
            Codes(examples, CandidateExampleKind.Invalid),
            Codes(examples, CandidateExampleKind.Valid));

        public Result<WordsExamplesEdit> Read(string text)
        {
            var parts = text.Split('|');
            return parts.Length == 4
                ? Result<WordsExamplesEdit>.Success(new WordsExamplesEdit(parts[0], parts[1].Split(','), parts[2].Split('~'), parts[3].Split('~')))
                : Result<WordsExamplesEdit>.Failure(new Error(ErrorCode.ExampleInvalid, "the edited examples: line 1: not a mapping."));
        }

        private static string Codes(WordsExamples examples, CandidateExampleKind kind) =>
            string.Join('~', examples.Examples.Where(example => example.Kind == kind).Select(example => example.Code.Value));
    }
}

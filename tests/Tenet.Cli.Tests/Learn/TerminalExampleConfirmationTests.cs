using Tenet.Agent.Learning;
using Tenet.Checks.RuleFiles;
using Tenet.Cli.Learn;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Cli.Tests.Learn;

// SPEC.md §7.17 step 3 (DECISIONS P3-11 a, T3.11b): the developer sees the examples and confirms them, edits them in
// $EDITOR, or cancels; only `c` confirms, the end of input cancels, and every printed line is escaped. The editor is a
// fake (R-TEST-4); the examples document is the real one.
public sealed class TerminalExampleConfirmationTests
{
    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private readonly FakeEditor editor = new();
    private readonly StringWriter output = new() { NewLine = "\n" };

    private static WordsExamples Proposed => new(
        "typescript",
        [Redactor.Redact("src/**/*.ts")],
        [
            new NewCandidateExample(CandidateExampleKind.Invalid, Redactor.Redact("db.query(1);"), CandidateExampleSource.Developer),
            new NewCandidateExample(CandidateExampleKind.Valid, Redactor.Redact("orders.list();\nreturn;"), CandidateExampleSource.Llm),
        ]);

    [Fact]
    public async Task FR22_C_ConfirmsTheShownExamples()
    {
        var confirmed = await ConfirmAsync("c\n");

        Assert.Equal("db.query(1);", confirmed.Value!.Examples[0].Code.Value);
        Assert.Equal(
            "tenet: learn --rule: confirm the examples of your rule; nothing is stored before you do.\n"
            + "rule:      Use the repository.\n"
            + "language:  typescript\n"
            + "files:     src/**/*.ts\n"
            + "invalid (breaks the rule) example 1 (yours):\n"
            + "  db.query(1);\n"
            + "valid (follows the rule) example 1 (written by the model):\n"
            + "  orders.list();\n"
            + "  return;\n"
            + WordsExamplesText.Prompt,
            output.ToString());
        Assert.Empty(editor.Opened);
    }

    [Theory]
    [InlineData("q\n")]
    [InlineData("")]
    [InlineData("yes\nx\nq\n")]
    public async Task FR22_Q_OrTheEndOfInput_Cancels_AndOtherAnswersAskAgain(string answers)
    {
        var confirmed = await ConfirmAsync(answers);

        Assert.True(confirmed.IsSuccess);
        Assert.Null(confirmed.Value);
    }

    [Fact]
    public async Task FR22_AnEditThatWasSaved_IsShownAgain_AndConfirmedWithC()
    {
        editor.Edit = text => Result<string>.Success(text.Replace("db.query(1);", "db.exec(2);", StringComparison.Ordinal));

        var confirmed = await ConfirmAsync("e\nc\n");

        Assert.Equal(["db.exec(2);", "orders.list();\nreturn;"], confirmed.Value!.Examples.Select(example => example.Code.Value));
        Assert.Equal(CandidateExampleSource.Developer, confirmed.Value.Examples[0].Source);
        Assert.Equal(CandidateExampleSource.Llm, confirmed.Value.Examples[1].Source);
        Assert.Contains("  db.exec(2);\n", output.ToString(), StringComparison.Ordinal);
    }

    // P3-9 (b), reused: with EDITOR unset the edit is unavailable and says so; the examples stay as they were.
    [Fact]
    public async Task FR22_AFailedEdit_SaysWhy_AndAsksAgainWithTheSameExamples()
    {
        editor.Edit = _ => Result<string>.Failure(new Error(ErrorCode.EditorUnavailable, "Edit is not available: set the EDITOR environment variable."));

        var confirmed = await ConfirmAsync("e\nc\n");

        Assert.Equal("db.query(1);", confirmed.Value!.Examples[0].Code.Value);
        Assert.Contains("tenet: learn --rule: Edit is not available: set the EDITOR environment variable.\n", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR22_AnUnchangedEdit_SaysSo()
    {
        await ConfirmAsync("e\nq\n");

        Assert.Contains("tenet: learn --rule: the examples were not changed.\n", output.ToString(), StringComparison.Ordinal);
    }

    // R-SEC-9: text from a model is escaped before it reaches the terminal.
    [Fact]
    public async Task FR22_AnExample_IsEscapedForTheTerminal()
    {
        var proposed = Proposed with
        {
            Examples = [new NewCandidateExample(CandidateExampleKind.Invalid, Redactor.Redact("a\u001b[2Jb"), CandidateExampleSource.Llm)],
        };

        await new TerminalExampleConfirmation(new StringReader("q\n"), output, Editing()).ConfirmAsync(Redactor.Redact("x"), proposed, Token);

        Assert.DoesNotContain("\u001b", output.ToString(), StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private WordsExamplesEditing Editing() => new(editor, new WordsExamplesDocument(), Redactor);

    private Task<Result<WordsExamples?>> ConfirmAsync(string answers) =>
        new TerminalExampleConfirmation(new StringReader(answers), output, Editing()).ConfirmAsync(Redactor.Redact("Use the repository."), Proposed, Token);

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
}

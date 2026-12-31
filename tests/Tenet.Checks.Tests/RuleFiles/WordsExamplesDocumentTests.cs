using Tenet.Checks.RuleFiles;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Checks.Tests.RuleFiles;

// SPEC.md §7.17 step 3 (DECISIONS P3-11 a, T3.11b): the YAML a developer edits before confirming the examples of a rule
// stated in words holds exactly language, files, invalid and valid, read back data only with the YAML rules of a rule
// file. A problem is ExampleInvalid and names a position, never a value (R-ERR-5); the limits of the values are checked
// later, by the run (DECISIONS P3-11 p, t).
public sealed class WordsExamplesDocumentTests
{
    private const string Secret = "sk-ant-api03-SECRETVALUE0123456789";

    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private readonly WordsExamplesDocument document = new();

    [Fact]
    public void FR22_TheWrittenDocument_ReadsBackAsTheSameExamples()
    {
        var examples = new WordsExamples(
            "typescript",
            [Redactor.Redact("src/routes/**/*.ts"), Redactor.Redact("src/api/*.ts")],
            [
                Example(CandidateExampleKind.Invalid, "db.query(1);\nreturn rows;\n"),
                Example(CandidateExampleKind.Invalid, "42"),
                Example(CandidateExampleKind.Valid, "  orders.list();"),
                Example(CandidateExampleKind.Valid, "a: b # not a comment"),
            ]);

        var read = document.Read(document.Write(examples));

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.Equal("typescript", read.Value.Language);
        Assert.Equal(["src/routes/**/*.ts", "src/api/*.ts"], read.Value.Files);
        Assert.Equal(["db.query(1);\nreturn rows;\n", "42"], read.Value.Invalid);
        Assert.Equal(["  orders.list();", "a: b # not a comment"], read.Value.Valid);
    }

    [Fact]
    public void FR22_TheDocument_StartsWithAComment_ThatSaysWhatToEdit()
    {
        var text = document.Write(new WordsExamples("python", [Redactor.Redact("**/*.py")], [Example(CandidateExampleKind.Invalid, "x")]));

        Assert.StartsWith("# ", text, StringComparison.Ordinal);
        Assert.Contains("\nlanguage: python\n", text, StringComparison.Ordinal);
        Assert.Contains("\nvalid: []\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR22_AnEditedDocument_GivesTheEditedValues_AndMayLeaveAKindEmpty()
    {
        const string Text = """
            language: javascript
            files: ["lib/**/*.js"]
            invalid:
              - var a = 1;
            valid: []
            """;

        var read = document.Read(Text).Value;

        Assert.Equal(("javascript", "lib/**/*.js", "var a = 1;", 0), (read.Language, read.Files.Single(), read.Invalid.Single(), read.Valid.Count));
    }

    // An editor may save the file with a byte order mark.
    [Fact]
    public void FR22_ALeadingByteOrderMark_IsDropped()
    {
        var read = document.Read("\uFEFFlanguage: go\nfiles: [\"*.go\"]\ninvalid: [x]\nvalid: [y]\n");

        Assert.True(read.IsSuccess);
    }

    public static TheoryData<string, string> Refused() => new()
    {
        { "files: [\"*.ts\"]\ninvalid: [x]\nvalid: [y]\n", "'language' is missing" },
        { "language: ts\nfiles: [\"*.ts\"]\ninvalid: [x]\nvalid: [y]\nrule: {kind: x}\n", "unknown key" },
        { "language: ts\nfiles: []\ninvalid: [x]\nvalid: [y]\n", "'files' must be a list" },
        { "language: ts\nfiles: [\"*.ts\"]\ninvalid: x\nvalid: [y]\n", "'invalid' must be a list" },
        { "language: ts\nfiles: [\"*.ts\"]\ninvalid: [{a: b}]\nvalid: [y]\n", "'invalid' must be a single value" },
        { "language: ts\nfiles: [\"*.ts\"]\ninvalid: [x]\nvalid: [null]\n", "'valid' must be text" },
        { "language: [ts]\nfiles: [\"*.ts\"]\ninvalid: [x]\nvalid: [y]\n", "'language' must be a single value" },
        { "language: &a ts\nfiles: [\"*.ts\"]\ninvalid: [*a]\nvalid: [y]\n", "" },
        { "- language\n", "" },
        { "language: ts\n---\nlanguage: go\n", "" },
        { "language: ts\nfiles: [\"*.ts\"\n", "" },
    };

    // Data only: one mapping of the four keys, no anchor, alias or tag; each value of its kind. The error never echoes a
    // value from the text.
    [Theory]
    [MemberData(nameof(Refused))]
    public void FR22_AnInvalidDocument_IsExampleInvalid_AndNamesNoValue(string text, string problem)
    {
        var read = document.Read(text.Replace("x]", Secret + "]", StringComparison.Ordinal));

        Assert.False(read.IsSuccess);
        Assert.Equal(ErrorCode.ExampleInvalid, read.Error.Code);
        Assert.Contains(problem, read.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, read.Error.Message, StringComparison.Ordinal);
        Assert.StartsWith("the edited examples: ", read.Error.Message, StringComparison.Ordinal);
    }

    private static NewCandidateExample Example(CandidateExampleKind kind, string code) =>
        new(kind, Redactor.Redact(code), CandidateExampleSource.Llm);
}

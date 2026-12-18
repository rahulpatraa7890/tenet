using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Results;
using Tenet.Profiles.Attribution;

namespace Tenet.Profiles.Tests.Attribution;

/// <summary>
/// SPEC.md §7.9 Details (DECISIONS W4-f T5.1-1): at pre-commit and in <c>tenet check</c>, the model of the newest
/// recorded AI edit of the same file whose LF-normalised written text holds the hit's redacted line (trimmed) as a
/// whole line; otherwise <c>unknown</c>.
/// </summary>
public sealed class AiEditLineAttributorTests : IModelAttributorContractTests
{
    private const string File = "src/a.ts";

    [Fact]
    public async Task FR13_ALineTheAiWrote_BelongsToThatEditsModel()
    {
        var store = new FakeAiEditAttributionStore(("claude-opus-5-5", "import x;\nlet total = 0;\nexport {};"));

        Assert.Equal("claude-opus-5-5", await AttributeAsync(store, "let total = 0;"));
    }

    // The newest edit is first; it wins when several edits wrote the line.
    [Fact]
    public async Task FR13_SeveralEditsWroteTheLine_TheNewestWins()
    {
        var store = new FakeAiEditAttributionStore(
            ("model-other", "nothing here"),
            ("model-newest", "let total = 0;"),
            ("model-older", "let total = 0;"));

        Assert.Equal("model-newest", await AttributeAsync(store, "let total = 0;"));
    }

    // The hit's line is trimmed, and is held as a whole line whatever its indentation in the written text.
    [Theory]
    [InlineData("    let total = 0;   ", "function f() {\n    let total = 0;\n}")]
    [InlineData("let total = 0;", "function f() {\n\tlet total = 0;  \n}")]
    [InlineData("\tlet total = 0;", "let total = 0;")]
    public async Task FR13_LeadingAndTrailingWhitespace_DoesNotMatter(string hitLine, string written) =>
        Assert.Equal("m", await AttributeAsync(new FakeAiEditAttributionStore(("m", written)), hitLine));

    [Theory]
    [InlineData("import x;\r\nlet total = 0;\r\nexport {};")]
    [InlineData("import x;\rlet total = 0;\rexport {};")]
    public async Task FR13_WrittenTextWithCrLfOrCrEndings_IsLfNormalised(string written) =>
        Assert.Equal("m", await AttributeAsync(new FakeAiEditAttributionStore(("m", written)), "let total = 0;"));

    // Part of a written line is not the whole line.
    [Theory]
    [InlineData("const t = let total = 0;")]
    [InlineData("let total = 0; // sum")]
    [InlineData("let total = 0")]
    public async Task FR13_TheLineOnlyInsideAWrittenLine_IsUnknown(string written) =>
        Assert.Equal(ModelName.Unknown, await AttributeAsync(new FakeAiEditAttributionStore(("m", written)), "let total = 0;"));

    [Fact]
    public async Task FR13_NoEditOfTheFile_IsUnknown() =>
        Assert.Equal(ModelName.Unknown, await AttributeAsync(new FakeAiEditAttributionStore(), "let total = 0;"));

    // A blank line, or one with no letter or digit, never matches, and the store is not asked.
    [Theory]
    [InlineData("")]
    [InlineData("   \t")]
    [InlineData("}")]
    [InlineData("  });  ")]
    [InlineData("*/")]
    public async Task FR13_ABlankOrLetterlessDigitlessLine_IsUnknown_WithoutAskingTheStore(string hitLine)
    {
        var store = new FakeAiEditAttributionStore(("m", "}\n});\n*/\n\n"));

        Assert.Equal(ModelName.Unknown, await AttributeAsync(store, hitLine));
        Assert.Empty(store.Calls);
    }

    [Theory]
    [InlineData("1;")]
    [InlineData("é;")]
    public async Task FR13_ALineWithOneDigitOrLetter_CanMatch(string line) =>
        Assert.Equal("m", await AttributeAsync(new FakeAiEditAttributionStore(("m", line)), line));

    // Candidates: the AI edits of the same file (exact path), newest first, at most 200.
    [Fact]
    public async Task FR13_AsksTheStoreForTheSameFile_AtMost200()
    {
        var store = new FakeAiEditAttributionStore();

        await AttributeAsync(store, "let total = 0;");

        Assert.Equal([(File, 200)], store.Calls);
    }

    [Fact]
    public async Task ADatabaseFailure_IsReturned()
    {
        var busy = new Error(ErrorCode.DatabaseBusy, "locked");

        var attributed = await new AiEditLineAttributor(new FakeAiEditAttributionStore(busy))
            .AttributeAsync(Input(File, "let total = 0;", null), Token);

        Assert.False(attributed.IsSuccess);
        Assert.Equal(ErrorCode.DatabaseBusy, attributed.Error.Code);
    }

    /// <inheritdoc />
    protected override IModelAttributor CreateAttributor() =>
        new AiEditLineAttributor(new FakeAiEditAttributionStore(("m", "")));

    private static async Task<string> AttributeAsync(FakeAiEditAttributionStore store, string hitLine)
    {
        var attributed = await new AiEditLineAttributor(store).AttributeAsync(Input(File, hitLine, "session-model"), Token);
        Assert.True(attributed.IsSuccess);
        return attributed.Value;
    }
}

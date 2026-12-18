using System.Text.Json;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RuleFiles;

// SPEC.md §7.7 "Edit" (DECISIONS P3-9 (b), (l)): the YAML a developer edits holds exactly summary, rationale, files, rule
// and message, read back data only with the YAML rules of a rule file. A problem is RuleInvalid and names no value.
public sealed class CandidateEditDocumentTests
{
    private const string Secret = "sk-ant-api03-SECRETVALUE0123456789";

    private static readonly CandidateEdit Edit = new(
        "Route files must not call the database directly.",
        "Keeps queries in one place.\nAnd testable.",
        ["src/routes/**/*.ts", "src/api/*.ts"],
        Json("""{"any":[{"pattern":"db.$METHOD($$$)"},{"kind":"call_expression","nthChild":1}],"not":{"regex":"true"}}"""),
        "Move this call into a repository function.");

    private readonly CandidateEditDocument document = new();

    [Fact]
    public void FR09_TheWrittenDocument_ReadsBackAsTheSameFields()
    {
        var read = document.Read(document.Write("db-via-repository", "typescript", Edit));

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.Equal((Edit.Summary, Edit.Rationale, Edit.Message), (read.Value.Summary, read.Value.Rationale, read.Value.Message));
        Assert.Equal(Edit.Files, read.Value.Files);
        RuleFileParserTests.AssertJson(Edit.Rule.GetRawText(), read.Value.Rule);
    }

    // The id and language cannot be edited: they are shown in a comment, never as keys.
    [Fact]
    public void FR09_TheIdAndLanguage_AreOnlyInAComment()
    {
        var text = document.Write("db-via-repository", "typescript", Edit);

        Assert.Contains("# ", text, StringComparison.Ordinal);
        Assert.Contains("db-via-repository", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\nid:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\nlanguage:", text, StringComparison.Ordinal);
        Assert.StartsWith("#", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR09_AnEditedDocument_GivesTheEditedValues()
    {
        const string Text = """
            summary: Use the repository.
            rationale: One place.
            files: ["src/**/*.ts"]
            rule:
              pattern: db.query($$$)
            message: Call orderRepository.
            """;

        var read = document.Read(Text).Value;

        Assert.Equal(("Use the repository.", "One place.", "Call orderRepository."), (read.Summary, read.Rationale, read.Message));
        Assert.Equal(["src/**/*.ts"], read.Files);
        RuleFileParserTests.AssertJson("""{"pattern":"db.query($$$)"}""", read.Rule);
    }

    public static TheoryData<string> Refused => new()
    {
        // An unknown key: the id and language cannot be edited.
        "id: other\nsummary: s\nrationale: r\nfiles: [a]\nrule: {pattern: x}\nmessage: m\n",
        // A missing key.
        "summary: s\nrationale: r\nfiles: [a]\nrule: {pattern: x}\n",
        // Not a mapping.
        "- a\n",
        // Two documents.
        "summary: s\n---\nsummary: t\n",
        // An anchor and an alias.
        "summary: &a s\nrationale: *a\nfiles: [a]\nrule: {pattern: x}\nmessage: m\n",
        // An explicit tag.
        "summary: !!str s\nrationale: r\nfiles: [a]\nrule: {pattern: x}\nmessage: m\n",
        // A text field that is a list.
        "summary: [s]\nrationale: r\nfiles: [a]\nrule: {pattern: x}\nmessage: m\n",
        // A text field that reads as a number.
        "summary: 12\nrationale: r\nfiles: [a]\nrule: {pattern: x}\nmessage: m\n",
        // files that is not a list of text.
        "summary: s\nrationale: r\nfiles: a\nrule: {pattern: x}\nmessage: m\n",
        "summary: s\nrationale: r\nfiles: [[a]]\nrule: {pattern: x}\nmessage: m\n",
        // A rule object with a key ast-grep's rule object does not have, or utility rules.
        "summary: s\nrationale: r\nfiles: [a]\nrule: {pattern: x, command: y}\nmessage: m\n",
        "summary: s\nrationale: r\nfiles: [a]\nrule: {matches: y}\nmessage: m\n",
        "summary: s\nrationale: r\nfiles: [a]\nrule: x\nmessage: m\n",
        // Not YAML.
        "summary: [s\n",
        // A duplicate key.
        "summary: s\nsummary: t\nrationale: r\nfiles: [a]\nrule: {pattern: x}\nmessage: m\n",
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void FR19_ADocumentThatIsNotExactlyTheEditableFields_IsRuleInvalid(string text)
    {
        var read = document.Read(text);

        Assert.False(read.IsSuccess);
        Assert.Equal(ErrorCode.RuleInvalid, read.Error.Code);
    }

    // R-ERR-5: an error never echoes a value from the text.
    [Fact]
    public void FR19_AnError_NeverEchoesAValue()
    {
        var read = document.Read($"summary: s\nrationale: r\nfiles: [a]\nrule: {{pattern: x, {Secret}: y}}\nmessage: m\n");

        Assert.False(read.IsSuccess);
        Assert.DoesNotContain(Secret, read.Error.Message, StringComparison.Ordinal);
    }

    // A rule nested deeper than a rule file allows is refused before the tree is built (no stack overflow).
    [Fact]
    public void FR19_DeepNesting_IsRefused()
    {
        var deep = string.Concat(Enumerable.Repeat("{not: ", 200)) + "{pattern: x}" + new string('}', 200);

        var read = document.Read($"summary: s\nrationale: r\nfiles: [a]\nrule: {deep}\nmessage: m\n");

        Assert.Equal(ErrorCode.RuleInvalid, read.Error.Code);
    }

    private static JsonElement Json(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        return parsed.RootElement.Clone();
    }
}

using Tenet.Core.Results;
using YamlDotNet.Core;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The errors of one rule file, one rule test file or one generated candidate (DECISIONS P3-5 c). Each names the file
/// (or the candidate) and a position, never a value or a key from the text, which could be a secret or anything else
/// (R-ERR-5). The id is safe to show: the store checked that it is a slug.
/// </summary>
internal sealed class RuleFileLabel
{
    private const string RuleFileFormat = "A rule file holds only the fields of SPEC.md §5.3 (FR-19).";

    private readonly ErrorCode code;

    /// <summary>The label of the rule file <c>.tenet/rules/&lt;<paramref name="id"/>&gt;.yml</c>.</summary>
    public RuleFileLabel(string id)
        : this($".tenet/rules/{id}.yml", ErrorCode.ConfigInvalid, RuleFileFormat, "the file", "a rule file")
    {
    }

    private RuleFileLabel(string path, ErrorCode code, string format, string subject, string document)
    {
        Path = path;
        this.code = code;
        Format = format;
        Subject = subject;
        Document = document;
    }

    /// <summary>The repo-relative path of the file, or the name of the candidate, as shown in every error.</summary>
    public string Path { get; }

    /// <summary>What the text may hold, said after an unknown key.</summary>
    public string Format { get; }

    /// <summary>How an error names the text as the subject of a sentence: <c>the file</c> or <c>the generated rule</c>.</summary>
    public string Subject { get; }

    /// <summary>How an error names the kind of text after <c>in</c>: <c>a rule file</c> or <c>the generated rule</c>.</summary>
    public string Document { get; }

    /// <summary>The label of the rule test file <c>.tenet/rules/tests/&lt;<paramref name="id"/>&gt;.test.yml</c> (SPEC.md §5.4).</summary>
    public static RuleFileLabel ForTests(string id) => new(
        $".tenet/rules/tests/{id}.test.yml",
        ErrorCode.ConfigInvalid,
        "A rule test file holds only id, valid and invalid (SPEC.md §5.4, FR-19).",
        "the file",
        "a rule file");

    /// <summary>
    /// The label of a rule pack (SPEC.md §5.8): its errors are ConfigInvalid and name a line and a column of the pack,
    /// never the path the developer gave or a value.
    /// </summary>
    public static RuleFileLabel ForPack() => new(
        "the pack",
        ErrorCode.ConfigInvalid,
        "A rule pack holds only the fields of SPEC.md §5.8 (FR-25).",
        "the pack",
        "a rule pack");

    /// <summary>The label of a generated candidate: its errors are RuleInvalid (SPEC.md §6, <c>ICandidateRuleParser</c>).</summary>
    public static RuleFileLabel ForCandidate() =>
        new("the generated rule", ErrorCode.RuleInvalid, RuleFileFormat, "the generated rule", "the generated rule");

    /// <summary>The label of the YAML a developer edits in <c>tenet review</c>: its errors are RuleInvalid (SPEC.md §7.7; DECISIONS P3-9 (l)).</summary>
    public static RuleFileLabel ForEdit() => new(
        "the edited rule",
        ErrorCode.RuleInvalid,
        "The edited rule holds only summary, rationale, files, rule and message (SPEC.md §7.7).",
        "the edited rule",
        "the edited rule");

    /// <summary>
    /// The label of the examples a developer edits before confirming a rule stated in words: its errors are
    /// ExampleInvalid (SPEC.md §7.17 step 3).
    /// </summary>
    public static RuleFileLabel ForExamples() => new(
        "the edited examples",
        ErrorCode.ExampleInvalid,
        "The edited examples hold only language, files, invalid and valid (SPEC.md §7.17).",
        "the edited examples",
        "the edited examples");

    public Error Invalid(string problem) => new(code, $"{Path}: {problem}");

    public Error InvalidAt(Mark mark, string problem) =>
        Invalid(FormattableString.Invariant($"line {mark.Line}, column {mark.Column}: {problem}"));

    /// <summary>A failed bounded read of this file, said without the reader's message, which names a local path.</summary>
    public Error ReadFailure(Error error, int maxBytes) => error.Code switch
    {
        ErrorCode.PathIsLink => new Error(ErrorCode.PathIsLink, $"{Path}: the file or a folder above it is a link, which Tenet does not read (FR-19)."),
        ErrorCode.FileNotEditable => Invalid($"the file is larger than {maxBytes} bytes or is not UTF-8 text."),
        _ => Invalid("the file cannot be read."),
    };

    /// <summary>
    /// A failed write of this file. The writer's message names a local path and a system message; the user sees the file
    /// and a reason (R-ERR-5).
    /// </summary>
    public Error WriteFailure(Error error) => error.Code == ErrorCode.PathIsLink
        ? new Error(ErrorCode.PathIsLink, $"{Path}: the file or a folder above it is a link, which Tenet does not write through; it was not saved.")
        : new Error(error.Code, $"{Path}: the file could not be written; it was not saved.");
}

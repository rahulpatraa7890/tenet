using Tenet.Core.Results;
using YamlDotNet.Core;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The errors of one rule file or rule test file. Each names the file and a position, never a value or a key from the
/// file, which could be a secret or anything else (R-ERR-5). The id is safe to show: the store checked that it is a slug.
/// </summary>
internal sealed class RuleFileLabel
{
    /// <summary>The label of the rule file <c>.tenet/rules/&lt;<paramref name="id"/>&gt;.yml</c>.</summary>
    public RuleFileLabel(string id)
        : this($".tenet/rules/{id}.yml", "A rule file holds only the fields of SPEC.md §5.3 (FR-19).")
    {
    }

    private RuleFileLabel(string path, string format)
    {
        Path = path;
        Format = format;
    }

    /// <summary>The repo-relative path of the file, as shown in every error.</summary>
    public string Path { get; }

    /// <summary>What the file may hold, said after an unknown key.</summary>
    public string Format { get; }

    /// <summary>The label of the rule test file <c>.tenet/rules/tests/&lt;<paramref name="id"/>&gt;.test.yml</c> (SPEC.md §5.4).</summary>
    public static RuleFileLabel ForTests(string id) =>
        new($".tenet/rules/tests/{id}.test.yml", "A rule test file holds only id, valid and invalid (SPEC.md §5.4, FR-19).");

    public Error Invalid(string problem) => new(ErrorCode.ConfigInvalid, $"{Path}: {problem}");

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

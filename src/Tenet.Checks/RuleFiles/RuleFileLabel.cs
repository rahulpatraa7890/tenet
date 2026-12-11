using Tenet.Core.Results;
using YamlDotNet.Core;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The errors of one rule file, or of one generated candidate (DECISIONS P3-5 c). Each names the file (or the candidate)
/// and a position, never a value or a key from the text, which could be a secret or anything else (R-ERR-5). The id is
/// safe to show: the store checked that it is a slug.
/// </summary>
internal sealed class RuleFileLabel
{
    private readonly ErrorCode code;

    public RuleFileLabel(string id)
        : this($".tenet/rules/{id}.yml", ErrorCode.ConfigInvalid)
    {
    }

    private RuleFileLabel(string path, ErrorCode code)
    {
        Path = path;
        this.code = code;
    }

    /// <summary>The repo-relative path of the file, or the name of the candidate, as shown in every error.</summary>
    public string Path { get; }

    /// <summary>The label of a generated candidate: its errors are RuleInvalid (SPEC.md §6, <c>ICandidateRuleParser</c>).</summary>
    public static RuleFileLabel ForCandidate() => new("the generated rule", ErrorCode.RuleInvalid);

    public Error Invalid(string problem) => new(code, $"{Path}: {problem}");

    public Error InvalidAt(Mark mark, string problem) =>
        Invalid(FormattableString.Invariant($"line {mark.Line}, column {mark.Column}: {problem}"));
}

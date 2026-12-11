using Tenet.Core.Results;
using YamlDotNet.Core;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The errors of one rule file. Each names the file and a position, never a value or a key from the file, which could be
/// a secret or anything else (R-ERR-5). The id is safe to show: the store checked that it is a slug.
/// </summary>
internal sealed class RuleFileLabel(string id)
{
    /// <summary>The repo-relative path of the file, as shown in every error.</summary>
    public string Path { get; } = $".tenet/rules/{id}.yml";

    public Error Invalid(string problem) => new(ErrorCode.ConfigInvalid, $"{Path}: {problem}");

    public Error InvalidAt(Mark mark, string problem) =>
        Invalid(FormattableString.Invariant($"line {mark.Line}, column {mark.Column}: {problem}"));
}

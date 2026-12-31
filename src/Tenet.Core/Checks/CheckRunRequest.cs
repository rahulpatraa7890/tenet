using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>
/// What one check run checks (SPEC.md §7.8). <c>Rules</c> are the rule files that loaded; the caller reports the ones that
/// did not. <c>Files</c> are repo-relative with forward slashes, read from the working tree under
/// <c>RepositoryRoot</c>, except those in <see cref="StagedFiles"/>. <c>ChangedLines</c> is null when every line counts
/// (<c>--all</c>, or <c>checks.changed_lines_only: false</c>). Violations are stored with <c>Source</c>, <c>SessionId</c>
/// (null outside a session) and <c>Tool</c>, and with the model the run's <c>IModelAttributor</c> gives each hit, from
/// <c>SessionModel</c> (the session's current model; null outside a session) or the recorded AI edits (SPEC.md §7.9).
/// Under <see cref="ViolationSource.Ci"/> local demotions and local <c>wrong</c> and <c>not_wanted</c> marks are ignored
/// (SPEC.md §7.12 step 3; DECISIONS W4-d T4.3 (3)). <c>FindUnusedSuppressions</c> is set under <c>--all</c> (SPEC.md
/// §7.8 step 8).
/// </summary>
public sealed record CheckRunRequest(
    string RepositoryRoot,
    IReadOnlyList<RuleFile> Rules,
    IReadOnlyList<string> Files,
    ChangedLines? ChangedLines,
    ViolationSource Source,
    string? SessionId,
    AiTool? Tool,
    string? SessionModel,
    bool FindUnusedSuppressions)
{
    /// <summary>
    /// The staged content of the files of <c>Files</c> that are checked from the index rather than the working tree (a
    /// partly staged file under <c>--staged</c>, by repo-relative path; DECISIONS W4-d T4.5 (8)); empty otherwise.
    /// </summary>
    public IReadOnlyDictionary<string, string> StagedFiles { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

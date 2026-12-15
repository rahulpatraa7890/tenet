using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Checks;

/// <summary>
/// What one check run checks (SPEC.md §7.8). <c>Rules</c> are the rule files that loaded; the caller reports the ones that
/// did not. <c>Files</c> are repo-relative with forward slashes, read from the working tree under
/// <c>RepositoryRoot</c>. <c>ChangedLines</c> is null when every line counts (<c>--all</c>, or
/// <c>checks.changed_lines_only: false</c>). Violations are stored with <c>Source</c>, <c>SessionId</c> (null outside a
/// session), <c>Tool</c> and <c>Model</c>. Under <see cref="ViolationSource.Ci"/> local demotions and local
/// <c>wrong</c> and <c>not_wanted</c> marks are ignored (SPEC.md §7.12 step 3; DECISIONS W4-d T4.3 (3)).
/// <c>FindUnusedSuppressions</c> is set under <c>--all</c> (SPEC.md §7.8 step 8).
/// </summary>
public sealed record CheckRunRequest(
    string RepositoryRoot,
    IReadOnlyList<RuleFile> Rules,
    IReadOnlyList<string> Files,
    ChangedLines? ChangedLines,
    ViolationSource Source,
    string? SessionId,
    AiTool? Tool,
    Redacted<string> Model,
    bool FindUnusedSuppressions);

namespace Tenet.Core.Checks;

/// <summary>
/// What the hit filters of one check run need (SPEC.md §7.8 step 3): the repository root, whose working tree holds the
/// checked files; the changed lines, or null when every line counts (<c>--all</c>, or
/// <c>checks.changed_lines_only: false</c>); and the staged content of the files checked from the index (a partly staged
/// file under <c>--staged</c>, by repo-relative path; DECISIONS W4-d T4.5 (8)), which is read in place of the working tree.
/// </summary>
public sealed record HitFilterContext(string RepositoryRoot, ChangedLines? ChangedLines, IReadOnlyDictionary<string, string>? StagedFiles = null);

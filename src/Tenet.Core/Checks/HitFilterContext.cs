namespace Tenet.Core.Checks;

/// <summary>
/// What the hit filters of one check run need (SPEC.md §7.8 step 3): the repository root, whose working tree holds the
/// checked files, and the changed lines, or null when every line counts (<c>--all</c>, or
/// <c>checks.changed_lines_only: false</c>).
/// </summary>
public sealed record HitFilterContext(string RepositoryRoot, ChangedLines? ChangedLines);

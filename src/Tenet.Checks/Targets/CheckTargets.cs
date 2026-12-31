using Tenet.Core.Checks;

namespace Tenet.Checks.Targets;

/// <summary>
/// The files a check run looks at (SPEC.md §7.8): repo-relative with forward slashes; the changed lines, or null when every
/// line counts; and the staged content of the files checked from the index (DECISIONS W4-d T4.5 (8)).
/// </summary>
public sealed record CheckTargets(IReadOnlyList<string> Files, ChangedLines? ChangedLines, IReadOnlyDictionary<string, string> StagedFiles)
{
    /// <summary>The selected files that are not checked, each with why (a partly staged file over 1 MiB; DECISIONS T4.5-a9).</summary>
    public IReadOnlyList<HitFilterNotice> Notices { get; init; } = [];
}

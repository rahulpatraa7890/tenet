using Tenet.Core.Git;

namespace Tenet.Core.Checks;

/// <summary>
/// The lines a check run reports on when only changed lines count (SPEC.md §7.8 step 3; DECISIONS W4-b). Paths are
/// repository-relative with forward slashes and are compared exactly (ordinal).
/// </summary>
public sealed class ChangedLines
{
    private readonly Dictionary<string, List<DiffHunk>> hunks;
    private readonly HashSet<string> wholeFiles;

    private ChangedLines(Dictionary<string, List<DiffHunk>> hunks, HashSet<string> wholeFiles)
    {
        this.hunks = hunks;
        this.wholeFiles = wholeFiles;
    }

    /// <summary>
    /// The changed lines of a git diff (<see cref="IGitClient.DiffAsync"/> or <see cref="IGitClient.StagedDiffAsync"/>):
    /// the lines its <paramref name="diff"/> hunks cover (a hunk that only removes lines covers none), and every line of
    /// each of <paramref name="targetFiles"/> that has no hunk and that git does not track (no entry of
    /// <paramref name="tracked"/> has its path): an untracked new file, which <c>git diff HEAD</c> does not list.
    /// </summary>
    public static ChangedLines FromDiff(IReadOnlyList<DiffHunk> diff, IReadOnlyList<string> targetFiles, IReadOnlyList<GitIndexEntry> tracked)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(targetFiles);
        ArgumentNullException.ThrowIfNull(tracked);

        var byFile = new Dictionary<string, List<DiffHunk>>(StringComparer.Ordinal);
        foreach (var hunk in diff)
        {
            if (!byFile.TryGetValue(hunk.File, out var list))
            {
                list = [];
                byFile.Add(hunk.File, list);
            }

            list.Add(hunk);
        }

        var trackedPaths = tracked.Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        var whole = targetFiles
            .Where(file => !byFile.ContainsKey(file) && !trackedPaths.Contains(file))
            .ToHashSet(StringComparer.Ordinal);
        return new ChangedLines(byFile, whole);
    }

    /// <summary>
    /// The changed lines of one AI edit in an agent hook (SPEC.md §7.8 step 3; DECISIONS W4-d T4.6 (1)): the 1-based
    /// <paramref name="lines"/> the edit wrote in <paramref name="file"/>, and no line of any other file.
    /// </summary>
    public static ChangedLines OfEdit(string file, IEnumerable<int> lines)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(lines);
        var hunks = lines.Distinct().Select(line => new DiffHunk(file, line, 1)).ToList();
        return new ChangedLines(new Dictionary<string, List<DiffHunk>>(StringComparer.Ordinal) { [file] = hunks }, new HashSet<string>(StringComparer.Ordinal));
    }

    /// <summary>Every line of <paramref name="file"/> and no line of any other file: an edit that created the file.</summary>
    public static ChangedLines OfWholeFile(string file)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        return new ChangedLines(new Dictionary<string, List<DiffHunk>>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal) { file });
    }

    /// <summary>True when 1-based <paramref name="line"/> of <paramref name="file"/> is changed.</summary>
    public bool Contains(string file, int line) =>
        wholeFiles.Contains(file)
        || (hunks.TryGetValue(file, out var list)
            && list.Any(hunk => line >= hunk.StartLine && line < hunk.StartLine + hunk.LineCount));
}

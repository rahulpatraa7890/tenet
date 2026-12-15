namespace Tenet.Core.Hooks;

/// <summary>
/// The file an AI tool's edit wrote and the lines it wrote there (SPEC.md §3.2, §7.8 step 3; DECISIONS W4-d T4.6 (1)), as
/// the tool's adapter read them from the payload. <see cref="FilePath"/> is the absolute path with this system's
/// separators. <see cref="ChangedLines"/> holds the 1-based lines of the new file the edit wrote, ascending; null when it
/// wrote the whole file (a <c>Write</c> that created it). An edit whose payload could not be read
/// (<see cref="Unreadable"/>) is never checked, and never as the whole file.
/// </summary>
public sealed record HookEdit
{
    private HookEdit(string? filePath, IReadOnlyList<int>? changedLines)
    {
        FilePath = filePath;
        ChangedLines = changedLines;
    }

    /// <summary>An edit whose file or lines the payload did not give in a form Tenet reads.</summary>
    public static HookEdit Unreadable { get; } = new(null, []);

    /// <summary>The edited file, or null when <see cref="IsReadable"/> is false.</summary>
    public string? FilePath { get; }

    /// <summary>The 1-based lines the edit wrote, ascending and distinct; null when it wrote the whole file.</summary>
    public IReadOnlyList<int>? ChangedLines { get; }

    /// <summary>True when the payload named the file and the lines.</summary>
    public bool IsReadable => FilePath is not null;

    /// <summary>An edit that wrote the whole of <paramref name="filePath"/>.</summary>
    public static HookEdit WholeFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return new HookEdit(filePath, null);
    }

    /// <summary>An edit that wrote <paramref name="lines"/> (1-based) of <paramref name="filePath"/>.</summary>
    public static HookEdit Lines(string filePath, IEnumerable<int> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(lines);
        var sorted = lines.Distinct().Order().ToArray();
        if (sorted.Length > 0 && sorted[0] < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(lines), "Lines are 1-based.");
        }

        return new HookEdit(filePath, sorted);
    }
}

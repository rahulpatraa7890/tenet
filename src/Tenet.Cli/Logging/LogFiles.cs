namespace Tenet.Cli.Logging;

/// <summary>Where the log files live and what they are called (SPEC.md §5.9), defined once (R-CODE-5).</summary>
internal static class LogFiles
{
    /// <summary>The folder under the repository root that holds <see cref="LogsFolder"/>.</summary>
    public const string TenetFolder = ".tenet";

    /// <summary>The log folder's name inside <see cref="TenetFolder"/>.</summary>
    public const string LogsFolder = "logs";

    /// <summary>The base file name; the rolling sink inserts the date (and a part number) before the extension.</summary>
    public const string BaseFileName = "tenet-.log";

    /// <summary>Matches every log file the rolling sink writes or deletes.</summary>
    public const string SearchPattern = "tenet-*.log";

    /// <summary>The full path of the log folder below <paramref name="repoRoot"/>.</summary>
    public static string LogsPath(string repoRoot) => Path.Combine(repoRoot, TenetFolder, LogsFolder);
}

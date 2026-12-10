namespace Tenet.Capture.Ingest;

/// <summary>
/// How Tenet opens a transcript: read-only (R-SEC-5), sharing every kind of access with the AI tool that keeps writing it,
/// and never when it reports a length of 0 (SPEC.md §7.1 step 3).
/// </summary>
internal static class TranscriptFile
{
    /// <summary>
    /// True when the file reports a length of 0: a FIFO or device does, and opening one for reading can wait for a writer
    /// (owner decision 2026-12-08). The length is the one of the file a link points to: on Windows a link reports its own
    /// length, which is 0.
    /// </summary>
    public static bool ReportsNoContent(string path)
    {
        try
        {
            var file = new FileInfo(path);
            var measured = file.LinkTarget is null ? file : file.ResolveLinkTarget(returnFinalTarget: true);
            return measured is FileInfo { Exists: true, Length: 0 };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The transcript opened for reading, or null when it cannot be opened.</summary>
    public static FileStream? OpenReadOnly(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Reads and writes the files <c>tenet init</c> adds to, inside a base folder it trusts (R-SEC-6). A file, or a folder
/// between the base folder and the file, that is a symbolic link, junction or other reparse point is refused, because
/// a repository could otherwise point Tenet's writes at another tool's data or the home folder. Text is UTF-8 and kept
/// exactly: a file that is not valid UTF-8 is refused rather than changed.
/// </summary>
internal sealed class GuardedFiles
{
    /// <summary>The largest file init adds to; hook configs, ignore files and AGENTS.md are far smaller.</summary>
    public const int MaxFileBytes = 4 * 1024 * 1024;

    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const UnixFileMode ExecutableMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>The text of <paramref name="path"/>, or null when it does not exist.</summary>
    public Result<string?> ReadText(string baseFolder, string path)
    {
        if (Refuse(baseFolder, path) is { } refused)
        {
            return Result<string?>.Failure(refused);
        }

        try
        {
            if (Directory.Exists(path))
            {
                return Result<string?>.Failure(NotEditable(path, "it is a folder"));
            }

            if (!File.Exists(path))
            {
                return Result<string?>.Success(null);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[MaxFileBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            return total > MaxFileBytes
                ? Result<string?>.Failure(NotEditable(path, $"it is larger than {MaxFileBytes} bytes"))
                : Result<string?>.Success(StrictUtf8.GetString(buffer, 0, total));
        }
        catch (System.Text.DecoderFallbackException)
        {
            return Result<string?>.Failure(NotEditable(path, "it is not UTF-8 text"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string?>.Failure(new Error(ErrorCode.FileWriteFailed, $"{path} cannot be read: {exception.Message}"));
        }
    }


    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/>, creating its folders. The text goes into a new temporary
    /// file in the same folder, which then replaces the file in one step, so nobody sees a half-written file and a hard
    /// link to the old file elsewhere is not written through. An existing file's Unix permissions are kept; a new file is
    /// executable on Unix when <paramref name="executable"/> is true, and is created only if nothing (not even a dangling
    /// link) is there.
    /// </summary>
    public Result WriteText(string baseFolder, string path, string text, bool executable)
    {
        if (Refuse(baseFolder, path) is { } refused)
        {
            return Result.Failure(refused);
        }

        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath)!;
        var temporary = Path.Combine(folder, $".{Path.GetFileName(fullPath)}.tenet-{Guid.NewGuid():N}.tmp");
        try
        {
            CreateFolders(baseFolder, folder);
            var exists = File.Exists(fullPath);

            // Checked once more right before the replace: a link created since the first check is refused. The rename
            // replaces a link itself rather than following it, and a new file is never moved over anything.
            if (Refuse(baseFolder, fullPath) is { } link)
            {
                return Result.Failure(link);
            }

            UnixFileMode? mode = OperatingSystem.IsWindows() ? null
                : exists ? File.GetUnixFileMode(fullPath)
                : executable ? ExecutableMode
                : null;
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(StrictUtf8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            if (mode is { } unixMode && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, unixMode);
            }

            File.Move(temporary, fullPath, overwrite: exists);
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(temporary);
            return Result.Failure(new Error(ErrorCode.FileWriteFailed, $"{path} cannot be written: {exception.Message}"));
        }
    }

    // Removes a temporary file left by a failed write.
    private static void DeleteQuietly(string temporary)
    {
        try
        {
            File.Delete(temporary);
        }
        catch (IOException)
        {
            // The write already failed and is reported; a leftover temporary file changes nothing the developer relies on.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }

    // Each missing folder is created and checked in turn, so a folder made a link meanwhile is not written through.
    private static void CreateFolders(string baseFolder, string folder)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(baseFolder), folder);
        var current = Path.GetFullPath(baseFolder);
        foreach (var part in relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (!Directory.Exists(current))
            {
                Directory.CreateDirectory(current);
            }

            if (IsLink(new DirectoryInfo(current)))
            {
                throw new IOException($"{current} is a link.");
            }
        }
    }

    /// <summary>Null when the path is inside the base folder and no part of it below the base folder is a link; else why not.</summary>
    internal static Error? Refuse(string baseFolder, string path)
    {
        var fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseFolder));
        var fullPath = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(fullBase + Path.DirectorySeparatorChar, comparison))
        {
            return new Error(ErrorCode.FileNotEditable, $"{path} is outside {baseFolder}, where Tenet does not write.");
        }

        try
        {
            var current = fullBase;
            foreach (var part in fullPath[(fullBase.Length + 1)..].Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (IsLink(entry))
                {
                    return new Error(
                        ErrorCode.PathIsLink,
                        $"{current} is a symbolic link, junction or other reparse point; Tenet does not write through links.");
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCode.FileWriteFailed, $"{path} cannot be checked: {exception.Message}");
        }
    }

    /// <summary>True when <paramref name="entry"/> is a symbolic link, junction or other reparse point (also a dangling one).</summary>
    internal static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));

    /// <summary>The error for a file Tenet leaves as it is, with the reason.</summary>
    internal static Error NotEditable(string path, string reason) =>
        new(ErrorCode.FileNotEditable, $"{path} was not changed: {reason}.");
}

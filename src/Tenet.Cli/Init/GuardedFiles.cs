using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Reads and writes the files <c>tenet init</c> adds to, inside a base folder it trusts (R-SEC-6). A file, or a folder
/// between the base folder and the file, that is a symbolic link, junction or other reparse point is refused, because
/// a repository could otherwise point Tenet's writes at another tool's data or the home folder. Text is UTF-8 and kept
/// exactly: a file that is not valid UTF-8 is refused rather than changed. It is the one <see cref="IGuardedFiles"/>, also
/// injected where another project reads or writes repository files, such as the rule file store (DECISIONS P3-1 l).
/// </summary>
internal sealed class GuardedFiles : IGuardedFiles
{
    /// <summary>The largest file init adds to; hook configs, ignore files and AGENTS.md are far smaller.</summary>
    public const int MaxFileBytes = 4 * 1024 * 1024;

    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const UnixFileMode ExecutableMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    // Runs before each step of a write; tests make one fail (R-SEC-17). Does nothing in Tenet itself.
    private readonly Action<WriteStep> beforeStep;

    /// <summary>Reads and writes files as described above.</summary>
    public GuardedFiles()
        : this(_ => { })
    {
    }

    internal GuardedFiles(Action<WriteStep> beforeStep) => this.beforeStep = beforeStep;

    /// <summary>
    /// The text of <paramref name="path"/>, or null when it does not exist. At most <paramref name="maxBytes"/> are read
    /// (SPEC.md §7.11, R-SEC-16), enforced while reading; a larger file is not editable. A file that reports a length of 0
    /// is not opened and reads as empty: a FIFO or device reports 0, and opening one could wait for a writer (owner
    /// decision Q7, 2026-12-08).
    /// </summary>
    public Result<string?> ReadText(string baseFolder, string path, int maxBytes = MaxFileBytes)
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

            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return Result<string?>.Success(null);
            }

            if (file.Length == 0)
            {
                return Result<string?>.Success(string.Empty);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[maxBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            return total > maxBytes
                ? Result<string?>.Failure(NotEditable(path, FormattableString.Invariant($"it is larger than {maxBytes} bytes")))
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
    public Result WriteText(string baseFolder, string path, string text, bool executable) =>
        Write(baseFolder, path, text, executable, createNew: false);

    /// <summary>
    /// Creates <paramref name="path"/> with <paramref name="text"/> through the same temporary file, but never replaces a file
    /// (DECISIONS P3-9 w): a file there before the write, or one that appears before the final move, fails with FileExists.
    /// The move without overwrite is the operating system's own check, so a file created meanwhile is not replaced.
    /// </summary>
    public Result CreateText(string baseFolder, string path, string text) =>
        Write(baseFolder, path, text, executable: false, createNew: true);

    private Result Write(string baseFolder, string path, string text, bool executable, bool createNew)
    {
        if (Refuse(baseFolder, path) is { } refused)
        {
            return Result.Failure(refused);
        }

        // Encoded first: text that is not valid UTF-16 (a lone surrogate) is refused before any file is made.
        byte[] bytes;
        try
        {
            bytes = StrictUtf8.GetBytes(text);
        }
        catch (System.Text.EncoderFallbackException)
        {
            return Result.Failure(NotEditable(path, "the new text cannot be written as UTF-8"));
        }

        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath)!;
        var temporary = Path.Combine(folder, $".{Path.GetFileName(fullPath)}.tenet-{Guid.NewGuid():N}.tmp");
        try
        {
            CreateFolders(baseFolder, folder);
            var exists = File.Exists(fullPath);
            if (createNew && (exists || Directory.Exists(fullPath)))
            {
                return Result.Failure(AlreadyThere(path));
            }

            // Checked once more after the folders are made and before the temporary file is written: a link created since the
            // first check is refused. A link made after this check is not followed either: the move replaces a link itself
            // rather than writing through it, and a new file is never moved over anything (overwrite is false).
            if (Refuse(baseFolder, fullPath) is { } link)
            {
                return Result.Failure(link);
            }

            UnixFileMode? mode = OperatingSystem.IsWindows() ? null
                : exists ? File.GetUnixFileMode(fullPath)
                : executable ? ExecutableMode
                : null;
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            // Created with its final mode, so a copy of a private file is never readable by others; the umask may take
            // bits away, so the mode is set again before the move.
            if (mode is { } createMode && !OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = createMode;
            }

            beforeStep(WriteStep.CreateTemporary);
            using (var stream = new FileStream(temporary, options))
            {
                beforeStep(WriteStep.Write);
                stream.Write(bytes);
                beforeStep(WriteStep.Flush);
                stream.Flush(flushToDisk: true);
            }

            beforeStep(WriteStep.SetMode);
            if (mode is { } unixMode && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, unixMode);
            }

            beforeStep(WriteStep.Move);
            File.Move(temporary, fullPath, overwrite: exists && !createNew);
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(temporary);
            if (createNew && (File.Exists(fullPath) || Directory.Exists(fullPath)))
            {
                return Result.Failure(AlreadyThere(path));
            }

            return Result.Failure(new Error(ErrorCode.FileWriteFailed, $"{path} cannot be written: {exception.Message}"));
        }
    }

    private static Error AlreadyThere(string path) =>
        new(ErrorCode.FileExists, $"{path} already exists and is never replaced; nothing was written.");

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

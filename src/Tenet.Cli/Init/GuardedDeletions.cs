using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Deletes the files and folders <c>tenet uninstall</c> removes (SPEC.md §7.11, §7.15), inside a base folder it trusts
/// (R-SEC-6). A file or folder that is a symbolic link, junction or other reparse point, or that has one between the base
/// folder and it, is refused, so nothing outside the base folder is ever deleted. A folder is deleted only when empty.
/// </summary>
internal sealed class GuardedDeletions
{
    /// <summary>Deletes the file at <paramref name="path"/>; a file that is not there is done.</summary>
    public Result DeleteFile(string baseFolder, string path)
    {
        if (GuardedFiles.Refuse(baseFolder, path) is { } refused)
        {
            return Result.Failure(refused);
        }

        try
        {
            if (Directory.Exists(path))
            {
                return Result.Failure(GuardedFiles.NotEditable(path, "it is a folder"));
            }

            // Checked once more right before the delete: a link made since the first check is refused.
            if (GuardedFiles.Refuse(baseFolder, path) is { } link)
            {
                return Result.Failure(link);
            }

            File.Delete(path);
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new Error(ErrorCode.FileWriteFailed, $"{path} cannot be deleted: {exception.Message}"));
        }
    }

    /// <summary>
    /// Deletes the folder at <paramref name="path"/> when it is empty: true when it is gone (or was not there), false when
    /// something is still in it, which is then kept.
    /// </summary>
    public Result<bool> DeleteEmptyFolder(string baseFolder, string path)
    {
        if (GuardedFiles.Refuse(baseFolder, path) is { } refused)
        {
            return Result<bool>.Failure(refused);
        }

        try
        {
            if (!Directory.Exists(path))
            {
                return Result<bool>.Success(!File.Exists(path));
            }

            if (Directory.EnumerateFileSystemEntries(path).Any())
            {
                return Result<bool>.Success(false);
            }

            // Not recursive: if something appeared since the check, the delete fails rather than removing it.
            Directory.Delete(path, recursive: false);
            return Result<bool>.Success(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Failure(new Error(ErrorCode.FileWriteFailed, $"{path} cannot be deleted: {exception.Message}"));
        }
    }
}

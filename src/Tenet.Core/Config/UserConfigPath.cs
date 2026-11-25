using Tenet.Core.Results;

namespace Tenet.Core.Config;

/// <summary>Finds the user config file (SPEC.md §5.1).</summary>
public static class UserConfigPath
{
    private const string Folder = "tenet";
    private const string FileName = "config.yml";

    /// <summary>The full path of the user config file, or <see cref="ErrorCode.ConfigInvalid"/> when no folder is known.</summary>
    public static Result<string> Resolve(ConfigFolders folders)
    {
        ArgumentNullException.ThrowIfNull(folders);

        if (folders.IsWindows)
        {
            return IsAbsolute(folders.AppData)
                ? Result<string>.Success(Path.Combine(folders.AppData!, Folder, FileName))
                : NoFolder("APPDATA is not set");
        }

        // The XDG base directory spec says a relative XDG_CONFIG_HOME is invalid and must be ignored.
        if (IsAbsolute(folders.XdgConfigHome))
        {
            return Result<string>.Success(Path.Combine(folders.XdgConfigHome!, Folder, FileName));
        }

        return IsAbsolute(folders.Home)
            ? Result<string>.Success(Path.Combine(folders.Home!, ".config", Folder, FileName))
            : NoFolder("neither XDG_CONFIG_HOME nor the home folder is set");
    }

    private static bool IsAbsolute(string? folder) => !string.IsNullOrEmpty(folder) && Path.IsPathFullyQualified(folder);

    private static Result<string> NoFolder(string reason) =>
        Result<string>.Failure(new Error(ErrorCode.ConfigInvalid, $"The user config folder cannot be found: {reason}."));
}

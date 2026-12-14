using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// <see cref="IExecutableLocator"/> over the folders the <c>PATH</c> environment variable lists, in order, and nothing
/// else: never the current folder, the folder of tenet itself or a repository (DECISIONS G4-b, SPEC.md §7.13). An
/// empty or relative entry would name a folder below the current one, so it is skipped. On Windows only an <c>.exe</c>
/// is a program: a <c>.cmd</c> or <c>.bat</c> runs through <c>cmd.exe</c>, whose own reading of the arguments would
/// break the no-shell rule (R-AOT-5). On Unix the file must have an execute bit. Each name is looked for once per
/// locator; the composition root makes one per graph, so a hook looks once per process (SPEC.md §3.3).
/// </summary>
public sealed class PathExecutableLocator : IExecutableLocator
{
    private const string PathVariable = "PATH";
    private const string WindowsProgramExtension = ".exe";
    private const UnixFileMode AnyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private readonly IEnvironmentVariables environment;
    private readonly bool windows;
    private readonly Lock gate = new();
    private readonly Dictionary<string, Result<string>> located = new(StringComparer.Ordinal);

    /// <summary>Looks in the folders of <paramref name="environment"/>'s PATH, by the rules of the running system.</summary>
    public PathExecutableLocator(IEnvironmentVariables environment)
        : this(environment, OperatingSystem.IsWindows())
    {
    }

    /// <summary>Looks by Windows rules when <paramref name="windows"/> is true (tests check them on every system).</summary>
    internal PathExecutableLocator(IEnvironmentVariables environment, bool windows)
    {
        ArgumentNullException.ThrowIfNull(environment);
        this.environment = environment;
        this.windows = windows;
    }

    /// <inheritdoc />
    public Result<string> Locate(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (gate)
        {
            if (!located.TryGetValue(name, out var result))
            {
                result = Search(name);
                located[name] = result;
            }

            return result;
        }
    }

    private Result<string> Search(string name)
    {
        var fileName = FileName(name);
        if (fileName is null)
        {
            return Result<string>.Failure(new Error(
                ErrorCode.ProcessStartFailed,
                $"'{name}' is not a program name Tenet looks for: it must be a bare file name{(windows ? " ending in .exe or with no extension" : "")}."));
        }

        foreach (var folder in Folders())
        {
            var candidate = Path.Join(folder, fileName);
            if (IsProgram(candidate))
            {
                return Result<string>.Success(candidate);
            }
        }

        return Result<string>.Failure(new Error(
            ErrorCode.ProcessStartFailed,
            $"'{name}' was not found in any folder listed in PATH. Tenet looks only there, never in the current folder."));
    }

    // The file name to look for, or null when `name` holds a folder or a drive, or on Windows an extension other than .exe.
    private string? FileName(string name)
    {
        if (name is "." or ".." || name.IndexOfAny(['/', '\\', '\0']) >= 0 || (windows && name.Contains(':', StringComparison.Ordinal)))
        {
            return null;
        }

        if (!windows)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        return extension.Length == 0 ? name + WindowsProgramExtension
            : string.Equals(extension, WindowsProgramExtension, StringComparison.OrdinalIgnoreCase) ? name
            : null;
    }

    private IEnumerable<string> Folders()
    {
        var path = environment.Get(PathVariable);
        if (string.IsNullOrEmpty(path))
        {
            yield break;
        }

        foreach (var entry in path.Split(windows ? ';' : ':'))
        {
            // Windows allows an entry in double quotes; the quotes are not part of the folder.
            var folder = windows && entry.Length >= 2 && entry[0] == '"' && entry[^1] == '"' ? entry[1..^1] : entry;
            if (folder.Length > 0 && Path.IsPathFullyQualified(folder))
            {
                yield return folder;
            }
        }
    }

    private bool IsProgram(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        if (windows || OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            return (File.GetUnixFileMode(path) & AnyExecute) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Removed or made unreadable since File.Exists: not a program Tenet can start.
            return false;
        }
    }
}

namespace Tenet.Core.Capture;

/// <summary>The Claude Code data folder from the values that decide it; the composition root reads them from the process.</summary>
public sealed class ClaudeHome : IClaudeHome
{
    /// <summary>
    /// The folder <paramref name="configDirectory"/> (the value of <c>CLAUDE_CONFIG_DIR</c>) when set, else
    /// <c>.claude</c> in <paramref name="userHome"/>. A relative value has no fixed place, so the folder is then unknown
    /// rather than guessed from the working folder.
    /// </summary>
    public ClaudeHome(string? configDirectory, string? userHome)
    {
        Folder = string.IsNullOrEmpty(configDirectory)
            ? FullPath(userHome) is { } home ? Path.Combine(home, ".claude") : null
            : FullPath(configDirectory);
    }

    /// <inheritdoc />
    public string? Folder { get; }

    private static string? FullPath(string? path) =>
        !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : null;
}

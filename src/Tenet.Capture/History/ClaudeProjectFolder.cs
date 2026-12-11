namespace Tenet.Capture.History;

/// <summary>
/// The folder of <c>&lt;claude&gt;/projects/</c> in which Claude Code keeps the transcripts of a working folder (SPEC.md
/// §7.18, owner decision P2-12 (a)): its path with every character outside <c>[A-Za-z0-9]</c> turned into <c>-</c>.
/// </summary>
internal static class ClaudeProjectFolder
{
    /// <summary>The folder name of <paramref name="path"/>: <c>D:\tenet</c> gives <c>D--tenet</c>.</summary>
    public static string Encode(string path) =>
        string.Create(path.Length, path, static (name, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                name[i] = char.IsAsciiLetterOrDigit(source[i]) ? source[i] : '-';
            }
        });

    /// <summary>
    /// True when the folder <paramref name="name"/> is the encoded root, or begins with it followed by <c>-</c> (a folder
    /// inside the root, or a sibling such as <c>repo-old</c>, which the cwd check then tells apart). Letter case is
    /// compared as the file system does, like the cwd check that follows.
    /// </summary>
    public static bool Matches(string name, string encodedRoot) =>
        name.StartsWith(encodedRoot, PathComparison)
        && (name.Length == encodedRoot.Length || name[encodedRoot.Length] == '-');

    /// <summary>Windows and macOS file systems ignore letter case; others do not.</summary>
    public static StringComparison PathComparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}

using System.Diagnostics;

namespace Tenet.Tests.Shared;

/// <summary>
/// Asks Windows itself, through <c>cmd /c dir /x</c>, which 8.3 short name a folder has. Tests decide whether to skip
/// with this, never with the code under test (so a broken short-name lookup cannot skip its own tests).
/// </summary>
internal static class ShortNameProbe
{
    /// <summary>True when a new folder with a long name inside <paramref name="parent"/> gets an 8.3 short name.</summary>
    public static bool VolumeGivesShortNames(string parent)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var probe = Directory.CreateDirectory(Path.Combine(parent, "tenet-probe-a-long-folder-name-" + Guid.NewGuid().ToString("N")[..8]));
        try
        {
            return ShortNameOf(probe.FullName) is not null;
        }
        finally
        {
            probe.Delete();
        }
    }

    /// <summary>The short name <c>dir /x</c> lists for the folder or file at <paramref name="fullPath"/>, or null when none.</summary>
    public static string? ShortNameOf(string fullPath)
    {
        var parent = Path.GetDirectoryName(fullPath)!;
        var name = Path.GetFileName(fullPath);
        using var dir = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/d", "/c", "dir", "/x", "/a", parent },
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        var output = dir.StandardOutput.ReadToEnd();
        dir.WaitForExit();

        // "<date> <time> <DIR or size> <short name> <long name>": the short name is the word before the long name.
        foreach (var line in output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (!text.EndsWith(" " + name, StringComparison.Ordinal))
            {
                continue;
            }

            var words = text[..^name.Length].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 0 && words[^1].Contains('~', StringComparison.Ordinal) ? words[^1] : null;
        }

        return null;
    }
}

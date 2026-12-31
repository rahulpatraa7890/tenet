using System.Collections.Frozen;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Reads the arguments of <c>pwsh</c> or <c>powershell</c> as the program does (SPEC.md §7.16, DECISIONS T4.7-1, T4.7-4):
/// its own options, by any leading part of their names, up to <c>-Command</c>, <c>-File</c> or the first plain argument.
/// </summary>
internal static class PowerShellArguments
{
    // Options whose value is the next argument, with their short names that are not a leading part of the long one.
    private static readonly string[] WithValue =
    [
        "executionpolicy", "ep", "version", "windowstyle", "outputformat", "of", "inputformat", "if", "configurationname",
        "configurationfile", "psconsolefile", "workingdirectory", "wd", "settingsfile", "custompipename", "encodedarguments", "ea",
    ];

    private static readonly FrozenSet<string> CommandNames =
        new[] { "commandwithargs", "cwa" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The command text PowerShell runs, or null when it runs none (a script file, or its input). False when the command
    /// is encoded (<c>-EncodedCommand</c>), so it cannot be read.
    /// </summary>
    public static bool TryReadCommand(IReadOnlyList<string> arguments, out string? command)
    {
        command = null;
        for (var i = 0; i < arguments.Count; i++)
        {
            if (OptionName(arguments[i]) is not { } name)
            {
                command = string.Join(' ', arguments.Skip(i));
                return true;
            }

            if (IsStartOf("encodedcommand", name) || name.Equals("ec", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (IsStartOf("command", name) || CommandNames.Contains(name))
            {
                command = string.Join(' ', arguments.Skip(i + 1));
                return true;
            }

            if (IsStartOf("file", name))
            {
                return true;
            }

            if (Array.Exists(WithValue, option => IsStartOf(option, name)) && i + 1 < arguments.Count && !arguments[i + 1].StartsWith('-'))
            {
                i++;
            }
        }

        return true;
    }

    // The name after -, -- or /, or null for a plain argument, also a path that starts with /.
    private static string? OptionName(string argument)
    {
        if (argument.Length < 2 || argument[0] is not ('-' or '/') || argument.AsSpan(1).IndexOfAny('/', '\\', '.') >= 0)
        {
            return null;
        }

        var name = argument[(argument.StartsWith("--", StringComparison.Ordinal) ? 2 : 1)..];
        return name.Length > 0 ? name : null;
    }

    private static bool IsStartOf(string option, string name) => option.StartsWith(name, StringComparison.OrdinalIgnoreCase);
}

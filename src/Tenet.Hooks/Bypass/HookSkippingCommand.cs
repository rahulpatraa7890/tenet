using System.Buffers;
using System.Collections.Frozen;
using Tenet.Core.Hooks;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds a git command that skips git's hooks in a shell command line (SPEC.md §7.16, FR-21), in any command of the line,
/// also inside substitutions, groups and shell wrappers. The line is read by the rules of the shell that runs it, each
/// git command by <see cref="GitArguments"/>, and the text a <see cref="ShellWrapper"/> runs is read again; text nested
/// too deep, or PowerShell's encoded command, cannot be read reliably and is found (DECISIONS T4.7-1, T4.7-4). The text
/// is only read (R-SEC-9).
/// </summary>
internal static class HookSkippingCommand
{
    /// <summary>How many shell wrappers inside one another are read; one more is found as skipping hooks.</summary>
    public const int MaxWrapperDepth = 4;

    // Words before a command, in either shell, that leave the command it runs unchanged; the options right after them are
    // skipped too. `return` and `.` run one in PowerShell only.
    private static readonly FrozenSet<string> PrefixWords =
        new[]
        {
            "{", "!", "if", "then", "else", "elif", "do", "while", "until", "time", "command", "builtin", "coproc", "exec",
            "nohup", "env", "return", ".",
        }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly SearchValues<char> AssignmentNameCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    /// <summary>
    /// True when a command in <paramref name="commandLine"/>, written in <paramref name="syntax"/>, is a git command that
    /// skips git's hooks.
    /// </summary>
    public static bool IsIn(string commandLine, ShellSyntax syntax, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        return IsIn(new WrappedText(commandLine, syntax), depth: 0, cancellationToken);
    }

    private static bool IsIn(WrappedText text, int depth, CancellationToken cancellationToken)
    {
        var script = text.Syntax == ShellSyntax.PowerShell
            ? PowerShellReader.Read(text.Text, cancellationToken)
            : PosixShellReader.Read(text.Text, cancellationToken);
        return script.IsTooDeep || script.Commands.Any(command => SkipsHooks(command, text.Syntax, depth, cancellationToken));
    }

    private static bool SkipsHooks(SimpleCommand command, ShellSyntax syntax, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = ProgramIndex(command.Words);
        if (start < 0)
        {
            return false;
        }

        var program = ProgramName(command.Words[start]);
        var arguments = command.Words.GetRange(start + 1, command.Words.Count - start - 1);
        if (program.Equals("git", StringComparison.OrdinalIgnoreCase))
        {
            return GitArguments.SkipHooks(arguments);
        }

        if (!ShellWrapper.Is(program, syntax))
        {
            return false;
        }

        return depth >= MaxWrapperDepth
            || !ShellWrapper.TryRead(program, arguments, command.Input, out var texts)
            || texts.Any(text => IsIn(text, depth + 1, cancellationToken));
    }

    // Where the program stands: after prefix words with their options, and assignments. -1 when there is none.
    private static int ProgramIndex(List<string> words)
    {
        var afterPrefixWord = false;
        for (var i = 0; i < words.Count; i++)
        {
            if (PrefixWords.Contains(words[i]) || (afterPrefixWord && words[i].StartsWith('-')))
            {
                afterPrefixWord = true;
            }
            else if (!IsAssignment(words[i]))
            {
                return i;
            }
        }

        return -1;
    }

    // The program's name without its folder and without .exe (`/usr/bin/git`, `C:\Program Files\Git\cmd\git.exe`).
    private static string ProgramName(string word)
    {
        var name = word[(word.LastIndexOfAny(['/', '\\']) + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^".exe".Length] : name;
    }

    // NAME=value before a command sets a variable for it.
    private static bool IsAssignment(string word)
    {
        var equals = word.IndexOf('=', StringComparison.Ordinal);
        return equals > 0
            && (char.IsAsciiLetter(word[0]) || word[0] == '_')
            && !word.AsSpan(1, equals - 1).ContainsAnyExcept(AssignmentNameCharacters);
    }
}

using System.Collections.Frozen;
using Tenet.Core.Hooks;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// The programs that run their arguments or input as commands (SPEC.md §7.16, DECISIONS T4.7-1, T4.7-4), and the text
/// each one runs, put together from its arguments as that program does it.
/// </summary>
internal static class ShellWrapper
{
    private delegate bool TextReader(IReadOnlyList<string> arguments, List<WrappedText> texts);

    private static readonly FrozenDictionary<string, (ShellSyntax Syntax, TextReader Read)> Wrappers = All();

    // Commands that exist only inside PowerShell.
    private static readonly FrozenSet<string> PowerShellOnly =
        new[] { "iex", "invoke-expression" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="program"/>, called from text in <paramref name="syntax"/>, is a wrapper.</summary>
    public static bool Is(string program, ShellSyntax syntax) =>
        Wrappers.ContainsKey(program) && (syntax == ShellSyntax.PowerShell || !PowerShellOnly.Contains(program));

    /// <summary>
    /// The texts the wrapper <paramref name="program"/> runs, given its <paramref name="arguments"/> and its
    /// <paramref name="input"/>; false when they cannot be read (PowerShell's encoded command).
    /// </summary>
    public static bool TryRead(string program, IReadOnlyList<string> arguments, string? input, out IReadOnlyList<WrappedText> texts)
    {
        var (syntax, read) = Wrappers[program];
        var found = new List<WrappedText>();
        texts = found;
        if (input is not null)
        {
            found.Add(new WrappedText(input, syntax));
        }

        return read(arguments, found);
    }

    private static FrozenDictionary<string, (ShellSyntax, TextReader)> All()
    {
        var wrappers = new Dictionary<string, (ShellSyntax, TextReader)>(StringComparer.OrdinalIgnoreCase)
        {
            ["eval"] = (ShellSyntax.Posix, ReadEval),
            ["cmd"] = (ShellSyntax.Posix, ReadCmd),
            ["pwsh"] = (ShellSyntax.PowerShell, ReadPowerShell),
            ["powershell"] = (ShellSyntax.PowerShell, ReadPowerShell),
            ["iex"] = (ShellSyntax.PowerShell, ReadInvokeExpression),
            ["invoke-expression"] = (ShellSyntax.PowerShell, ReadInvokeExpression),
        };
        foreach (var shell in new[] { "sh", "bash", "dash", "zsh", "ksh", "mksh", "ash", "fish" })
        {
            wrappers[shell] = (ShellSyntax.Posix, ReadShell);
        }

        return wrappers.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    // Each argument is read as a command line, whichever one -c makes the script.
    private static bool ReadShell(IReadOnlyList<string> arguments, List<WrappedText> texts)
    {
        texts.AddRange(arguments.Select(argument => new WrappedText(argument, ShellSyntax.Posix)));
        return true;
    }

    // eval joins its arguments with spaces and reads the result again, so quotes around them are gone.
    private static bool ReadEval(IReadOnlyList<string> arguments, List<WrappedText> texts)
    {
        texts.Add(new WrappedText(string.Join(' ', arguments), ShellSyntax.Posix));
        return true;
    }

    // cmd gets its command line with the quotes, so an argument stays one word; one quoted command line is read as such.
    private static bool ReadCmd(IReadOnlyList<string> arguments, List<WrappedText> texts)
    {
        var command = arguments.SkipWhile(IsOption).ToList();
        if (command.Count == 0)
        {
            return true;
        }

        texts.Add(new WrappedText(string.Join(' ', command.Select(QuotedWord)), ShellSyntax.Posix));
        if (command[0].Contains(' ', StringComparison.Ordinal))
        {
            texts.Add(new WrappedText(string.Join(' ', command), ShellSyntax.Posix));
        }

        return true;
    }

    private static bool ReadPowerShell(IReadOnlyList<string> arguments, List<WrappedText> texts)
    {
        if (!PowerShellArguments.TryReadCommand(arguments, out var command))
        {
            return false;
        }

        if (command is not null)
        {
            texts.Add(new WrappedText(command, ShellSyntax.PowerShell));
        }

        return true;
    }

    private static bool ReadInvokeExpression(IReadOnlyList<string> arguments, List<WrappedText> texts)
    {
        texts.Add(new WrappedText(string.Join(' ', arguments.SkipWhile(argument => argument.StartsWith('-'))), ShellSyntax.PowerShell));
        return true;
    }

    private static bool IsOption(string argument) => argument.StartsWith('-') || argument.StartsWith('/');

    // The word quoted so that a POSIX shell reads it back unchanged.
    private static string QuotedWord(string word) => "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}

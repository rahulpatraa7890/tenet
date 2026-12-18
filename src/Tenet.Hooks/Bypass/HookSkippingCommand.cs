using System.Buffers;
using System.Collections.Frozen;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds a git command that skips git's hooks in a shell command line (SPEC.md §7.16, FR-21): a <c>git commit</c> with
/// <c>--no-verify</c> or <c>-n</c>, or a <c>git push</c> with <c>--no-verify</c>, in any command of the line. It reads the
/// options as git does: <c>-n</c> among other short options in one word (<c>-an</c>), an unambiguous abbreviation of
/// <c>--no-verify</c>, git's own options before the subcommand, and values that only look like options (<c>-m -n</c>,
/// <c>-mn</c>) or paths after <c>--</c> are not options. A git command whose own option <c>-c</c> or <c>--config-env</c>
/// sets <c>core.hooksPath</c> is found whatever its subcommand. A shell wrapper (<c>bash -c</c>, <c>cmd /c</c>,
/// <c>eval</c>, …) is read again: each argument as a command line, and the arguments from the first one that is not an
/// option as one command; a wrapper nested more than <see cref="MaxWrapperDepth"/> deep, or PowerShell's encoded command,
/// cannot be read reliably and is found (DECISIONS T4.7-1). The text is only read (R-SEC-9).
/// </summary>
internal static class HookSkippingCommand
{
    /// <summary>How many shell wrappers inside one another are read; one more is found as skipping hooks.</summary>
    public const int MaxWrapperDepth = 4;

    private const string HooksPathKey = "core.hooksPath";

    // git reads an unambiguous prefix of a long option as the option; `--no-ver` could also be `--no-verbose`, which both
    // commit and push have, so git refuses it and nothing is committed or pushed.
    private static readonly FrozenSet<string> NoVerify =
        new[] { "--no-veri", "--no-verif", "--no-verify" }.ToFrozenSet(StringComparer.Ordinal);

    // Words before a command that leave the command it runs unchanged; the options right after them are skipped too.
    private static readonly FrozenSet<string> PrefixWords =
        new[] { "{", "!", "if", "then", "else", "elif", "do", "while", "until", "time", "command", "exec", "nohup", "env" }
            .ToFrozenSet(StringComparer.Ordinal);

    // git's own options (before the subcommand) whose value is the next word.
    private static readonly FrozenSet<string> GitOptionsWithValue =
        new[] { "-C", "-c", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--config-env", "--attr-source" }
            .ToFrozenSet(StringComparer.Ordinal);

    private static readonly Subcommand Commit = new(
        SkipsHooksShort: 'n',
        ShortWithValue: "mFCct",
        ShortWithStuckValue: "uS",
        LongWithValue: new[]
        {
            "--message", "--file", "--reuse-message", "--reedit-message", "--fixup", "--squash", "--author", "--date",
            "--template", "--cleanup", "--trailer", "--pathspec-from-file",
        }.ToFrozenSet(StringComparer.Ordinal));

    // At git push, -n is --dry-run, which skips no hook.
    private static readonly Subcommand Push = new(
        SkipsHooksShort: null,
        ShortWithValue: "o",
        ShortWithStuckValue: "",
        LongWithValue: new[] { "--push-option", "--repo", "--receive-pack", "--exec" }.ToFrozenSet(StringComparer.Ordinal));

    // Programs that run their arguments as a command, and PowerShell, whose encoded command cannot be read.
    private static readonly FrozenSet<string> Wrappers =
        new[] { "sh", "bash", "dash", "zsh", "ksh", "mksh", "ash", "fish", "pwsh", "powershell", "cmd", "eval" }
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> PowerShells =
        new[] { "pwsh", "powershell" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly SearchValues<char> AssignmentNameCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    private static readonly FrozenDictionary<string, Subcommand> Subcommands =
        new Dictionary<string, Subcommand>(StringComparer.Ordinal) { ["commit"] = Commit, ["push"] = Push }
            .ToFrozenDictionary(StringComparer.Ordinal);

    private enum Phase
    {
        CommandStart,
        AfterPrefixWord,
        GitOptions,
        SubcommandArguments,
        WrapperArguments,
        Ignored,
    }

    /// <summary>True when a command in <paramref name="commandLine"/> is a git commit or push that skips git's hooks.</summary>
    public static bool IsIn(string commandLine, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        return IsIn(commandLine, depth: 0, cancellationToken);
    }

    private static bool IsIn(string commandLine, int depth, CancellationToken cancellationToken)
    {
        var phase = Phase.CommandStart;
        Subcommand? subcommand = null;
        var skipNext = false;
        var configValueNext = false;
        string? wrapper = null;
        var wrapperArguments = new List<string>();
        foreach (var word in ShellWords.Read(commandLine, cancellationToken))
        {
            if (word is null)
            {
                if (wrapper is not null && WrapperSkipsHooks(wrapper, wrapperArguments, depth, cancellationToken))
                {
                    return true;
                }

                (phase, subcommand, skipNext, configValueNext, wrapper) = (Phase.CommandStart, null, false, false, null);
                wrapperArguments.Clear();
                continue;
            }

            if (configValueNext)
            {
                configValueNext = false;
                if (SetsHooksPath(word))
                {
                    return true;
                }

                continue;
            }

            if (skipNext)
            {
                skipNext = false;
                continue;
            }

            switch (phase)
            {
                case Phase.CommandStart or Phase.AfterPrefixWord:
                    phase = AtCommandStart(word, phase);
                    if (phase == Phase.WrapperArguments)
                    {
                        wrapper = ProgramName(word);
                    }

                    break;
                case Phase.WrapperArguments:
                    wrapperArguments.Add(word);
                    break;
                case Phase.GitOptions:
                    if (word is "-c" or "--config-env")
                    {
                        configValueNext = true;
                    }
                    else if (word.StartsWith("--config-env=", StringComparison.Ordinal))
                    {
                        if (SetsHooksPath(word["--config-env=".Length..]))
                        {
                            return true;
                        }
                    }
                    else if (word.StartsWith('-'))
                    {
                        skipNext = GitOptionsWithValue.Contains(word);
                    }
                    else
                    {
                        phase = Subcommands.TryGetValue(word, out subcommand) ? Phase.SubcommandArguments : Phase.Ignored;
                    }

                    break;
                case Phase.SubcommandArguments:
                    if (word is "--" or "--end-of-options")
                    {
                        phase = Phase.Ignored;
                    }
                    else if (subcommand!.SkipsHooks(word, out skipNext))
                    {
                        return true;
                    }

                    break;
                default:
                    break;
            }
        }

        return false;
    }

    private static Phase AtCommandStart(string word, Phase phase)
    {
        // A prefix word, and an option right after one, lead to the command; an assignment leaves the phase as it was.
        if (PrefixWords.Contains(word) || (phase == Phase.AfterPrefixWord && word.StartsWith('-')))
        {
            return Phase.AfterPrefixWord;
        }

        if (IsAssignment(word))
        {
            return phase;
        }

        if (IsGit(word))
        {
            return Phase.GitOptions;
        }

        return Wrappers.Contains(ProgramName(word)) ? Phase.WrapperArguments : Phase.Ignored;
    }

    // A wrapper's arguments: each read as a command line, and those from the first that is not an option (does not start
    // with - or /) read as one command, as eval and cmd /c join them.
    private static bool WrapperSkipsHooks(string wrapper, List<string> arguments, int depth, CancellationToken cancellationToken)
    {
        if (depth >= MaxWrapperDepth || (PowerShells.Contains(wrapper) && arguments.Exists(IsEncodedCommandOption)))
        {
            return true;
        }

        foreach (var argument in arguments)
        {
            if (IsIn(argument, depth + 1, cancellationToken))
            {
                return true;
            }
        }

        var command = arguments.FindIndex(argument => !argument.StartsWith('-') && !argument.StartsWith('/'));
        return command >= 0 && IsIn(string.Join(' ', arguments.Skip(command)), depth + 1, cancellationToken);
    }

    // PowerShell takes any leading part of -EncodedCommand, and -ec, after - or /.
    private static bool IsEncodedCommandOption(string argument)
    {
        if (argument.Length < 2 || argument[0] is not ('-' or '/'))
        {
            return false;
        }

        var name = argument[1..];
        return "encodedcommand".StartsWith(name, StringComparison.OrdinalIgnoreCase) || name.Equals("ec", StringComparison.OrdinalIgnoreCase);
    }

    // The value of git's -c or --config-env: the key, up to the first =, is core.hooksPath in any letter case.
    private static bool SetsHooksPath(string value)
    {
        var equals = value.IndexOf('=', StringComparison.Ordinal);
        var key = equals < 0 ? value : value[..equals];
        return key.Equals(HooksPathKey, StringComparison.OrdinalIgnoreCase);
    }

    // The program's name without its folder and without .exe.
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

    // `git`, `git.exe`, or either named by a path (`/usr/bin/git`, `C:\Program Files\Git\cmd\git.exe`).
    private static bool IsGit(string word) => ProgramName(word).Equals("git", StringComparison.OrdinalIgnoreCase);

    /// <summary>The options of one git subcommand that matter for finding a skipped hook.</summary>
    /// <param name="SkipsHooksShort">The short option that skips hooks, or null when it has none.</param>
    /// <param name="ShortWithValue">Short options whose value is the rest of the word, or else the next word.</param>
    /// <param name="ShortWithStuckValue">Short options whose optional value is the rest of the word.</param>
    /// <param name="LongWithValue">Long options whose value, written without <c>=</c>, is the next word.</param>
    private sealed record Subcommand(char? SkipsHooksShort, string ShortWithValue, string ShortWithStuckValue, FrozenSet<string> LongWithValue)
    {
        /// <summary>True when <paramref name="word"/> skips hooks; <paramref name="valueFollows"/> when the next word is its value.</summary>
        public bool SkipsHooks(string word, out bool valueFollows)
        {
            valueFollows = false;
            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                valueFollows = LongWithValue.Contains(word);
                return NoVerify.Contains(word);
            }

            if (word.Length < 2 || word[0] != '-')
            {
                return false;
            }

            // Short options in one word: each letter is an option until one that takes the rest of the word as its value.
            for (var i = 1; i < word.Length; i++)
            {
                if (word[i] == SkipsHooksShort)
                {
                    return true;
                }

                if (ShortWithValue.Contains(word[i], StringComparison.Ordinal))
                {
                    valueFollows = i == word.Length - 1;
                    return false;
                }

                if (ShortWithStuckValue.Contains(word[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return false;
        }
    }
}

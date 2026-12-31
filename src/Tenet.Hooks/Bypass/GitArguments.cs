using System.Collections.Frozen;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds hook skipping in the arguments of one <c>git</c> command (SPEC.md §7.16, FR-21), read as git reads them:
/// <c>-n</c> where it is the short form of <c>--no-verify</c> (<c>commit</c> and <c>am</c>), also among other short options
/// in one word (<c>-an</c>), an unambiguous abbreviation of <c>--no-verify</c>, git's
/// own options before the subcommand, and values that only look like options (<c>-m -n</c>, <c>-mn</c>) or paths after
/// <c>--</c> are not options. git's own option <c>-c</c> or <c>--config-env</c> setting <c>core.hooksPath</c> is found
/// whatever the subcommand (DECISIONS T4.7-1), and so is <c>git config</c> writing or removing it (T4.7-5,
/// T4.7-7).
/// </summary>
internal static class GitArguments
{
    private const string ConfigEnvironmentPrefix = "--config-env=";

    // git reads an unambiguous prefix of a long option as the option; `--no-ver` could also be `--no-verbose`, which
    // commit, push and rebase have, so git refuses it and nothing happens.
    private static readonly FrozenSet<string> NoVerify =
        new[] { "--no-veri", "--no-verif", "--no-verify" }.ToFrozenSet(StringComparer.Ordinal);

    // git's own options (before the subcommand) whose value is the next word.
    private static readonly FrozenSet<string> OptionsWithValue =
        new[] { "-C", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--attr-source" }
            .ToFrozenSet(StringComparer.Ordinal);

    private static readonly Subcommand Commit = new(
        SkipsHooksShort: 'n',
        ShortWithValue: "mFCct",
        ShortWithStuckValue: "uS",
        LongWithValue: new[]
        {
            "--message", "--file", "--reuse-message", "--reedit-message", "--fixup", "--squash", "--author", "--date",
            "--template", "--cleanup", "--trailer", "--pathspec-from-file",
        }.ToFrozenSet(StringComparer.Ordinal),
        NoVerify);

    // At git push, -n is --dry-run, which skips no hook.
    private static readonly Subcommand Push = new(
        SkipsHooksShort: null,
        ShortWithValue: "o",
        ShortWithStuckValue: "",
        LongWithValue: new[] { "--push-option", "--repo", "--receive-pack", "--exec" }.ToFrozenSet(StringComparer.Ordinal),
        NoVerify);

    // At git merge and git rebase, -n is --no-stat. Merge also has --no-verify-signatures, so it takes no abbreviation.
    private static readonly Subcommand Merge = new(
        SkipsHooksShort: null,
        ShortWithValue: "mFsX",
        ShortWithStuckValue: "S",
        LongWithValue: new[] { "--message", "--file", "--strategy", "--strategy-option", "--into-name", "--cleanup" }
            .ToFrozenSet(StringComparer.Ordinal),
        new[] { "--no-verify" }.ToFrozenSet(StringComparer.Ordinal));

    private static readonly Subcommand Rebase = new(
        SkipsHooksShort: null,
        ShortWithValue: "CxsX",
        ShortWithStuckValue: "Sr",
        LongWithValue: new[] { "--onto", "--exec", "--strategy", "--strategy-option", "--whitespace", "--empty", "--trailer" }
            .ToFrozenSet(StringComparer.Ordinal),
        NoVerify);

    // git am has no other option that starts with --no-v.
    private static readonly Subcommand Am = new(
        SkipsHooksShort: 'n',
        ShortWithValue: "Cp",
        ShortWithStuckValue: "S",
        LongWithValue: new[]
        {
            "--directory", "--exclude", "--include", "--whitespace", "--patch-format", "--quoted-cr", "--empty", "--resolvemsg",
        }.ToFrozenSet(StringComparer.Ordinal),
        NoVerify.Concat(["--no-v", "--no-ve", "--no-ver"]).ToFrozenSet(StringComparer.Ordinal));

    private static readonly FrozenDictionary<string, Func<IReadOnlyList<string>, bool>> Subcommands =
        new Dictionary<string, Func<IReadOnlyList<string>, bool>>(StringComparer.Ordinal)
        {
            ["commit"] = Commit.SkipsHooks,
            ["push"] = Push.SkipsHooks,
            ["merge"] = Merge.SkipsHooks,
            ["rebase"] = Rebase.SkipsHooks,
            ["am"] = Am.SkipsHooks,
            ["config"] = GitConfigArguments.ChangeHooksPath,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>True when git, called with <paramref name="arguments"/>, skips its hooks.</summary>
    public static bool SkipHooks(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            var word = arguments[i];
            if (word is "-c" or "--config-env")
            {
                i++;
                if (i < arguments.Count && SetsHooksPath(arguments[i]))
                {
                    return true;
                }
            }
            else if (word.StartsWith(ConfigEnvironmentPrefix, StringComparison.Ordinal))
            {
                if (SetsHooksPath(word[ConfigEnvironmentPrefix.Length..]))
                {
                    return true;
                }
            }
            else if (word.StartsWith('-'))
            {
                i += OptionsWithValue.Contains(word) ? 1 : 0;
            }
            else
            {
                return Subcommands.TryGetValue(word, out var skipsHooks) && skipsHooks([.. arguments.Skip(i + 1)]);
            }
        }

        return false;
    }

    // The value of git's -c or --config-env: the key is the part up to the first =.
    private static bool SetsHooksPath(string value) => GitConfigArguments.IsHooksPath(value.Split('=', 2)[0]);

    /// <summary>The options of one git subcommand that matter for finding a skipped hook.</summary>
    /// <param name="SkipsHooksShort">The short option that skips hooks, or null when it has none.</param>
    /// <param name="ShortWithValue">Short options whose value is the rest of the word, or else the next word.</param>
    /// <param name="ShortWithStuckValue">Short options whose optional value is the rest of the word.</param>
    /// <param name="LongWithValue">Long options whose value, written without <c>=</c>, is the next word.</param>
    /// <param name="NoVerify"><c>--no-verify</c> and the abbreviations of it that git accepts.</param>
    private sealed record Subcommand(
        char? SkipsHooksShort, string ShortWithValue, string ShortWithStuckValue, FrozenSet<string> LongWithValue, FrozenSet<string> NoVerify)
    {
        /// <summary>True when one of <paramref name="arguments"/>, up to <c>--</c>, skips hooks.</summary>
        public bool SkipsHooks(IReadOnlyList<string> arguments)
        {
            for (var i = 0; i < arguments.Count && arguments[i] is not ("--" or "--end-of-options"); i++)
            {
                if (SkipsHooks(arguments[i], out var valueFollows))
                {
                    return true;
                }

                i += valueFollows ? 1 : 0;
            }

            return false;
        }

        private bool SkipsHooks(string word, out bool valueFollows)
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

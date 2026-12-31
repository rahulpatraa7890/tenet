using System.Collections.Frozen;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds <c>git config</c> writing a value to <c>core.hooksPath</c> or removing it (SPEC.md §7.16, DECISIONS T4.7-5,
/// T4.7-7), in its older form (<c>git config [--add] core.hooksPath x</c>, <c>--unset</c>, <c>--unset-all</c>) and its
/// newer one (<c>git config set core.hooksPath x</c>, <c>unset</c>). Reading the value and listing the config are not
/// found.
/// </summary>
internal static class GitConfigArguments
{
    private const string HooksPathKey = "core.hooksPath";

    private static readonly FrozenSet<string> OptionsWithValue =
        new[] { "-f", "--file", "--blob", "--type", "--default", "--comment", "--value", "--url" }.ToFrozenSet(StringComparer.Ordinal);

    // --unset, --unset-all and the abbreviations git accepts.
    private const string UnsetPrefix = "--unset";

    // Options that make the call read, list or edit, or change a whole section.
    private static readonly string[] OtherActionPrefixes =
        ["--get", "--list", "-l", "--edit", "-e", "--rename-section", "--remove-section"];

    /// <summary>True when <paramref name="key"/> is <c>core.hooksPath</c>, in any letter case.</summary>
    public static bool IsHooksPath(string key) => key.Equals(HooksPathKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <c>git config</c>, called with <paramref name="arguments"/>, writes or removes <c>core.hooksPath</c>.</summary>
    public static bool ChangeHooksPath(IReadOnlyList<string> arguments)
    {
        var words = new List<string>();
        var isUnset = false;
        for (var i = 0; i < arguments.Count; i++)
        {
            var word = arguments[i];

            // After the key, a word that starts with - is the value.
            if (!word.StartsWith('-') || (words.Count > 0 && IsHooksPath(words[^1])))
            {
                words.Add(word);
            }
            else if (Array.Exists(OtherActionPrefixes, prefix => word.StartsWith(prefix, StringComparison.Ordinal)))
            {
                return false;
            }
            else if (word.StartsWith(UnsetPrefix, StringComparison.Ordinal))
            {
                isUnset = true;
            }
            else
            {
                i += OptionsWithValue.Contains(word) ? 1 : 0;
            }
        }

        // `set`, `unset`, `get` and the other newer actions stand where the key stands in the older form.
        return words switch
        {
            ["unset", var key, ..] => IsHooksPath(key),
            ["set", var key, _, ..] => IsHooksPath(key),
            [var key, ..] => IsHooksPath(key) && (isUnset || words.Count > 1),
            _ => false,
        };
    }
}

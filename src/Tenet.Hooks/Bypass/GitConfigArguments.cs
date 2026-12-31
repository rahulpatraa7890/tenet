using System.Collections.Frozen;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Finds <c>git config</c> writing a value to <c>core.hooksPath</c> (SPEC.md §7.16, DECISIONS T4.7-5), in its older form
/// (<c>git config [--add] core.hooksPath x</c>) and its newer one (<c>git config set core.hooksPath x</c>). Reading the
/// value and listing the config are not found.
/// </summary>
internal static class GitConfigArguments
{
    private const string HooksPathKey = "core.hooksPath";

    private static readonly FrozenSet<string> OptionsWithValue =
        new[] { "-f", "--file", "--blob", "--type", "--default", "--comment", "--value", "--url" }.ToFrozenSet(StringComparer.Ordinal);

    // Options that make the call read, list, remove or edit; what follows the key is then not a value to write.
    private static readonly string[] OtherActionPrefixes =
        ["--get", "--unset", "--list", "-l", "--edit", "-e", "--rename-section", "--remove-section"];

    /// <summary>True when <paramref name="key"/> is <c>core.hooksPath</c>, in any letter case.</summary>
    public static bool IsHooksPath(string key) => key.Equals(HooksPathKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <c>git config</c>, called with <paramref name="arguments"/>, writes <c>core.hooksPath</c>.</summary>
    public static bool WriteHooksPath(IReadOnlyList<string> arguments)
    {
        var words = new List<string>();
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
            else
            {
                i += OptionsWithValue.Contains(word) ? 1 : 0;
            }
        }

        // `get`, `unset` and the other newer actions stand where the key stands in the older form.
        var key = words is ["set", ..] ? 1 : 0;
        return words.Count > key + 1 && IsHooksPath(words[key]);
    }
}

using System.Text;
using System.Text.RegularExpressions;

namespace Tenet.Core.Checks;

/// <summary>
/// Which repo-relative files a rule applies to (SPEC.md §7.6; DECISIONS P3-6 (c), (d)): one of its globs matches the
/// whole path, with the pinned ast-grep's semantics, and the file's extension has the rule's language. A glob Tenet
/// cannot read (an unclosed <c>[</c> or <c>{</c>) matches nothing. Globs are rule-file data, so they are only ever
/// compiled into a linear-time regex here, never handed to git or a shell (R-SEC-9).
/// </summary>
public sealed class RuleFileMatcher
{
    private readonly string language;
    private readonly IReadOnlyList<Regex> globs;

    private RuleFileMatcher(string language, IReadOnlyList<Regex> globs)
    {
        this.language = language;
        this.globs = globs;
    }

    /// <summary>The matcher of <paramref name="rule"/>'s language and globs.</summary>
    public static RuleFileMatcher For(RuleCheck rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return new RuleFileMatcher(rule.Language, [.. rule.Files.Select(Compile).OfType<Regex>()]);
    }

    /// <summary>True when the rule applies to the repo-relative, forward-slash <paramref name="path"/>.</summary>
    public bool Matches(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return string.Equals(AstGrepLanguages.ForFile(path), language, StringComparison.Ordinal)
            && globs.Any(glob => glob.IsMatch(path));
    }

    // ast-grep 0.51.3 (globset with literal separators off, measured in DECISIONS P3-6 (d)): `*` and `?` also match `/`;
    // `**/` at the start of the glob or of an alternative, and `/**/` inside, match zero or more folders; `[...]` is a
    // class (`!` or `^` negates, a leading `]` is literal); `{a,b}` is an alternation that may nest, whose empty
    // alternatives are dropped (`{}` adds nothing). Everything else, a backslash included, is literal and case-sensitive.
    private static Regex? Compile(string glob)
    {
        // One list of alternatives per open `{`; the bottom one is the whole glob, with a single alternative.
        var open = new Stack<List<StringBuilder>>();
        open.Push([new StringBuilder()]);
        for (var i = 0; i < glob.Length;)
        {
            var current = open.Peek()[^1];
            if (current.Length == 0 && (i == 0 || open.Count > 1) && string.CompareOrdinal(glob, i, "**/", 0, 3) == 0)
            {
                current.Append("(?:.*/)?");
                i += 3;
            }
            else if (string.CompareOrdinal(glob, i, "/**/", 0, 4) == 0)
            {
                current.Append("/(?:.*/)?");
                i += 4;
            }
            else if (glob[i] == '*')
            {
                current.Append(".*");
                i++;
            }
            else if (glob[i] == '?')
            {
                current.Append('.');
                i++;
            }
            else if (glob[i] == '[')
            {
                if (ReadClass(glob, i, current) is not { } next)
                {
                    return null;
                }

                i = next;
            }
            else if (glob[i] == '{')
            {
                open.Push([new StringBuilder()]);
                i++;
            }
            else if (glob[i] == ',' && open.Count > 1)
            {
                open.Peek().Add(new StringBuilder());
                i++;
            }
            else if (glob[i] == '}' && open.Count > 1)
            {
                var alternatives = open.Pop().Where(alternative => alternative.Length > 0).ToArray();
                if (alternatives.Length > 0)
                {
                    open.Peek()[^1].Append("(?:").AppendJoin('|', alternatives).Append(')');
                }

                i++;
            }
            else
            {
                current.Append(Regex.Escape(glob[i].ToString()));
                i++;
            }
        }

        if (open.Count != 1)
        {
            return null;
        }

        try
        {
            return new Regex(
                $@"\A(?:{open.Pop()[0]})\z", RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking);
        }
        catch (ArgumentException)
        {
            // A class range written backwards, such as [z-a].
            return null;
        }
    }

    // Appends the class that starts at `start` (a `[`) and returns the index after its `]`, or null when it never closes.
    private static int? ReadClass(string glob, int start, StringBuilder pattern)
    {
        var i = start + 1;
        var negated = i < glob.Length && glob[i] is '!' or '^';
        if (negated)
        {
            i++;
        }

        var close = glob.IndexOf(']', i < glob.Length && glob[i] == ']' ? i + 1 : i);
        if (close < 0)
        {
            return null;
        }

        pattern.Append(negated ? "[^" : "[");
        for (var j = i; j < close; j++)
        {
            if (j + 2 < close && glob[j + 1] == '-')
            {
                pattern.Append(ClassCharacter(glob[j])).Append('-').Append(ClassCharacter(glob[j + 2]));
                j += 2;
            }
            else
            {
                pattern.Append(ClassCharacter(glob[j]));
            }
        }

        pattern.Append(']');
        return close + 1;
    }

    private static string ClassCharacter(char character) =>
        character is '\\' or '^' or '[' or ']' or '-' ? "\\" + character : character.ToString();
}

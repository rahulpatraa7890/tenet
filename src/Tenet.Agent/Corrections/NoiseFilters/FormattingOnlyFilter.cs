using System.Text;
using Tenet.Core.Corrections;

namespace Tenet.Agent.Corrections.NoiseFilters;

/// <summary>
/// Drops a hunk whose two sides are equal after removing all whitespace, unifying the quote characters <c>'</c>,
/// <c>"</c> and <c>`</c>, and comparing import lines as a set (SPEC.md §7.2; DECISIONS P2-5, P2-28).
/// </summary>
public sealed class FormattingOnlyFilter : INoiseFilter
{
    // Whether a line is an import line, given the trimmed line and its compact form, by file extension; a file whose
    // extension is not listed has no import rule.
    private static readonly Dictionary<string, Func<string, string, bool>> ImportRules = new(StringComparer.Ordinal)
    {
        [".ts"] = IsTypeScriptOrJavaScriptImport,
        [".tsx"] = IsTypeScriptOrJavaScriptImport,
        [".js"] = IsTypeScriptOrJavaScriptImport,
        [".jsx"] = IsTypeScriptOrJavaScriptImport,
        [".mjs"] = IsTypeScriptOrJavaScriptImport,
        [".cjs"] = IsTypeScriptOrJavaScriptImport,
        [".py"] = IsPythonImport,
    };

    /// <inheritdoc/>
    public bool Drops(CandidateHunk hunk)
    {
        var isImport = ImportRules.GetValueOrDefault(Path.GetExtension(hunk.File), NoImportRule);
        var ai = Normalise(hunk.AiLines, isImport);
        var committed = Normalise(hunk.CommittedLines, isImport);
        return string.Equals(ai.Code, committed.Code, StringComparison.Ordinal) && ai.Imports.SetEquals(committed.Imports);
    }

    private static (string Code, HashSet<string> Imports) Normalise(IReadOnlyList<string> lines, Func<string, string, bool> isImport)
    {
        var code = new StringBuilder();
        var imports = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var compact = Compact(line);
            if (isImport(line.Trim(), compact))
            {
                imports.Add(compact);
            }
            else
            {
                code.Append(compact);
            }
        }

        return (code.ToString(), imports);
    }

    // The line with every whitespace character removed and every quote character turned into '"'.
    private static string Compact(string line)
    {
        var compact = new StringBuilder(line.Length);
        foreach (var c in line)
        {
            if (!char.IsWhiteSpace(c))
            {
                compact.Append(c is '\'' or '`' ? '"' : c);
            }
        }

        return compact.ToString();
    }

    private static bool NoImportRule(string trimmed, string compact) => false;

    // `import …`, `export … from`, and `require(` lines: one that starts with `require(`, or a `const`, `let` or `var`
    // line holding `= require(` (DECISIONS P2-28 (d)).
    private static bool IsTypeScriptOrJavaScriptImport(string trimmed, string compact) =>
        StartsWithWord(trimmed, "import") ||
        (StartsWithWord(trimmed, "export") && ContainsWord(trimmed, "from")) ||
        trimmed.StartsWith("require(", StringComparison.Ordinal) ||
        ((StartsWithWord(trimmed, "const") || StartsWithWord(trimmed, "let") || StartsWithWord(trimmed, "var")) &&
            compact.Contains("=require(", StringComparison.Ordinal));

    // `import …` and `from … import` lines.
    private static bool IsPythonImport(string trimmed, string compact) =>
        StartsWithWord(trimmed, "import") || (StartsWithWord(trimmed, "from") && ContainsWord(trimmed, "import"));

    private static bool StartsWithWord(string text, string word) =>
        text.StartsWith(word, StringComparison.Ordinal) && !IsIdentifierChar(text, word.Length);

    private static bool ContainsWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            if (!IsIdentifierChar(text, at - 1) && !IsIdentifierChar(text, at + word.Length))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIdentifierChar(string text, int index) =>
        index >= 0 && index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] is '_' or '$');
}

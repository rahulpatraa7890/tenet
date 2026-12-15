using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Text;

namespace Tenet.Cli.Learn;

/// <summary>
/// The text the confirmation dialogue of <c>tenet learn --rule</c> prints (SPEC.md §7.17 step 3): the statement, the
/// language, the globs and every example whole (each is a snippet within its limits), with who wrote it. The examples come
/// from a model or a file, so every line is escaped as <c>doctor</c> does (§7.14, R-SEC-9).
/// </summary>
internal static class WordsExamplesText
{
    /// <summary>The line that asks for a choice.</summary>
    public const string Prompt = "[c]onfirm these examples, [e]dit them in $EDITOR, or [q] cancel? ";

    /// <summary>The lines that show <paramref name="examples"/> for <paramref name="statement"/>.</summary>
    public static IReadOnlyList<string> Examples(Redacted<string> statement, WordsExamples examples)
    {
        var lines = new List<string>
        {
            "tenet: learn --rule: confirm the examples of your rule; nothing is stored before you do.",
            "rule:      " + TerminalText.Escape(statement.Value.ReplaceLineEndings(" ")),
            "language:  " + TerminalText.Escape(examples.Language),
            "files:     " + TerminalText.Escape(string.Join(", ", examples.Files.Select(glob => glob.Value))),
        };
        Kind(lines, examples, CandidateExampleKind.Invalid, "invalid (breaks the rule)");
        Kind(lines, examples, CandidateExampleKind.Valid, "valid (follows the rule)");
        return lines;
    }

    private static void Kind(List<string> lines, WordsExamples examples, CandidateExampleKind kind, string name)
    {
        var number = 0;
        foreach (var example in examples.Examples.Where(example => example.Kind == kind))
        {
            var by = example.Source == CandidateExampleSource.Developer ? "yours" : "written by the model";
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{name} example {++number} ({by}):"));
            lines.AddRange(example.Code.Value.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(line => "  " + TerminalText.Escape(line)));
        }
    }
}

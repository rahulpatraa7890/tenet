using Tenet.Agent.Corrections;
using Tenet.Agent.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Generation;

namespace Tenet.Agent.Generation;

/// <summary>
/// The limits of an example of a rule stated in words (SPEC.md §7.17 step 1; DECISIONS P3-11 d, j, p): not blank, at
/// most <c>learning.max_correction_lines</c> lines and 4,000 characters, checked on the redacted text; and a set of
/// examples holds at least one invalid and one valid example.
/// </summary>
public static class WordsExampleLimits
{
    /// <summary>The most examples C6 may write of each kind.</summary>
    public const int MaxPerKind = 5;

    /// <summary>True when the redacted <paramref name="text"/> is not blank and is within the snippet limits.</summary>
    public static bool Fits(string text, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(text);
        return !string.IsNullOrWhiteSpace(text) && SnippetCut.Cut(text, maxLines).Length == LineEndings.ToLf(text).Length;
    }

    /// <summary>True when every example fits and there is at least one invalid and one valid example.</summary>
    public static bool AreComplete(WordsExamples examples, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(examples);
        return examples.Examples.Any(example => example.Kind == CandidateExampleKind.Invalid)
            && examples.Examples.Any(example => example.Kind == CandidateExampleKind.Valid)
            && examples.Examples.All(example => Fits(example.Code.Value, maxLines));
    }
}
